using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Updates;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests;

public sealed class AppUpdatesTests : IAsyncDisposable
{
    private static readonly string[] AllAssets =
        ["SessionInsights-win-x64.zip", "SessionInsights-win-x64.zip.sha256", "SessionInsights-win-x64.zip.sigstore.json"];

    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

    private readonly FakeClock clock = new();
    private readonly FakeGitHub github = new();
    private AppUpdates? sut;

    public static TheoryData<string, string, bool> AvailabilityVectors()
    {
        var data = new TheoryData<string, string, bool>();
        foreach (var v in Vectors().GetProperty("availability").EnumerateArray())
        {
            data.Add(v.GetProperty("installed").GetString()!, v.GetProperty("tag").GetString()!, v.GetProperty("available").GetBoolean());
        }

        return data;
    }

    public static TheoryData<string, bool> TagVectors()
    {
        var data = new TheoryData<string, bool>();
        foreach (var v in Vectors().GetProperty("tags").EnumerateArray())
        {
            data.Add(v.GetProperty("tag").GetString()!, v.GetProperty("stable").GetBoolean());
        }

        return data;
    }

    private static JsonElement Vectors() =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "update-version-vectors.json"))).RootElement;

    private AppUpdates Create(string installed = "1.2.3", bool isInstalled = true) =>
        sut = new AppUpdates(new FakeFactory(github), new FakeVersion(installed), new FakeLayout(isInstalled), clock, NullLogger<AppUpdates>.Instance);

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Release(string tag, bool prerelease = false, bool draft = false, IEnumerable<string>? assets = null, string state = "uploaded") =>
        Json(JsonSerializer.Serialize(new
        {
            tag_name = tag,
            prerelease,
            draft,
            assets = (assets ?? AllAssets).Select(name => new { name, state }).ToArray(),
        }));

    private static HttpResponseMessage RateLimited(DateTimeOffset? reset = null, HttpStatusCode status = HttpStatusCode.Forbidden)
    {
        var response = Json("{\"message\":\"API rate limit exceeded for 203.0.113.1.\"}", status);
        response.Headers.Add("X-RateLimit-Remaining", "0");
        if (reset is not null)
        {
            response.Headers.Add("X-RateLimit-Reset", reset.Value.ToUnixTimeSeconds().ToString());
        }

        return response;
    }

    [Theory]
    [MemberData(nameof(AvailabilityVectors))]
    public async Task A_stable_release_is_offered_by_the_version_rules(string installed, string tag, bool expected)
    {
        github.Respond = _ => Task.FromResult(Release(tag));

        var result = await Create(installed).CheckNowAsync(TestContext.Current.CancellationToken);

        result.Status.Error.ShouldBe(AppUpdateErrors.None);
        result.Status.Available.ShouldBe(expected);
        result.Status.LatestTag.ShouldBe(tag);
        result.Status.LatestVersion.ShouldBe(tag[1..]);
        result.Status.CurrentVersion.ShouldBe(installed);
        result.Fresh.ShouldBeTrue();
    }

    [Theory]
    [MemberData(nameof(TagVectors))]
    public async Task Only_a_vX_Y_Z_tag_is_a_stable_release(string tag, bool stable)
    {
        github.Respond = _ => Task.FromResult(Release(tag));

        var result = await Create("0.0.1").CheckNowAsync(TestContext.Current.CancellationToken);

        result.Status.Error.ShouldBe(stable ? AppUpdateErrors.None : AppUpdateErrors.InvalidRelease);
        result.Status.Available.ShouldBe(stable);
        (result.Status.LatestTag is null).ShouldBe(!stable);
    }

    [Theory]
    [InlineData("v9.9.9", true, false, "1.2.3")]
    [InlineData("v9.9.9", true, false, "1.2.3-preview")]
    [InlineData("v9.9.9", false, true, "1.2.3")]
    [InlineData("v9.9.9", false, true, "1.2.3-preview")]
    [InlineData("v9.9.9-preview", false, false, "1.2.3")]
    [InlineData("v9.9.9-preview", false, false, "1.2.3-preview")]
    [InlineData("v9.9.9-preview.7", false, false, "1.2.3")]
    [InlineData("v9.9.9-preview.7", false, false, "1.2.3-preview")]
    public async Task A_prerelease_a_draft_or_a_preview_tag_is_never_offered(string tag, bool prerelease, bool draft, string installed)
    {
        github.Respond = _ => Task.FromResult(Release(tag, prerelease, draft));

        var status = (await Create(installed).CheckNowAsync(TestContext.Current.CancellationToken)).Status;

        status.Error.ShouldBe(AppUpdateErrors.InvalidRelease);
        status.Available.ShouldBeFalse();
        status.LatestTag.ShouldBeNull();
        status.CurrentVersion.ShouldBe(installed);
    }

    [Theory]
    [InlineData("1.2.3-invalid")]
    [InlineData("1.2.3-dev.4")]
    [InlineData("1.2")]
    [InlineData("dev")]
    [InlineData("")]
    public async Task An_installed_version_that_is_not_a_release_version_is_rejected_without_a_github_call(string installed)
    {
        github.Respond = _ => throw new InvalidOperationException("must not be called");

        var status = (await Create(installed).CheckNowAsync(TestContext.Current.CancellationToken)).Status;

        github.Calls.ShouldBe(0);
        status.Error.ShouldBe(AppUpdateErrors.InvalidRelease);
        status.Available.ShouldBeFalse();
    }

    [Fact]
    public async Task The_request_asks_the_latest_release_without_a_cached_answer()
    {
        HttpRequestMessage? seen = null;
        github.Respond = request =>
        {
            seen = request;
            return Task.FromResult(Release("v1.2.4"));
        };

        await Create().CheckNowAsync(TestContext.Current.CancellationToken);

        seen!.Method.ShouldBe(HttpMethod.Get);
        seen.RequestUri!.ToString().ShouldBe("https://api.github.com/repos/qvotaxon/ai-session-stats/releases/latest");
        seen.Headers.CacheControl!.NoCache.ShouldBeTrue();
    }

    [Theory]
    [InlineData("SessionInsights-win-x64.zip")]
    [InlineData("SessionInsights-win-x64.zip.sha256")]
    [InlineData("SessionInsights-win-x64.zip.sigstore.json")]
    public async Task A_newer_release_is_not_offered_until_all_three_assets_are_uploaded(string missing)
    {
        github.Respond = _ => Task.FromResult(Release("v1.2.4", assets: AllAssets.Where(a => a != missing)));

        var status = (await Create().CheckNowAsync(TestContext.Current.CancellationToken)).Status;

        status.Error.ShouldBe(AppUpdateErrors.NotReady);
        status.Available.ShouldBeFalse();
        status.LatestTag.ShouldBeNull();
    }

    [Fact]
    public async Task A_release_with_only_the_archive_is_not_offered_and_the_installed_version_stays_visible()
    {
        github.Respond = _ => Task.FromResult(Release("v1.2.4", assets: [AllAssets[0]]));

        var status = (await Create().CheckNowAsync(TestContext.Current.CancellationToken)).Status;

        status.Error.ShouldBe(AppUpdateErrors.NotReady);
        status.Available.ShouldBeFalse();
        status.CurrentVersion.ShouldBe("1.2.3");
    }

    [Fact]
    public async Task A_release_without_the_sigstore_bundle_is_not_offered_to_a_preview_install_either()
    {
        github.Respond = _ => Task.FromResult(Release("v1.2.3", assets: AllAssets.Take(2)));

        var status = (await Create("1.2.3-preview").CheckNowAsync(TestContext.Current.CancellationToken)).Status;

        status.Error.ShouldBe(AppUpdateErrors.NotReady);
        status.Available.ShouldBeFalse();
        status.CurrentVersion.ShouldBe("1.2.3-preview");
    }

    [Fact]
    public async Task An_asset_that_is_not_uploaded_does_not_count()
    {
        github.Respond = _ => Task.FromResult(Release("v1.2.4", state: "starter"));

        var status = (await Create().CheckNowAsync(TestContext.Current.CancellationToken)).Status;

        status.Error.ShouldBe(AppUpdateErrors.NotReady);
        status.Available.ShouldBeFalse();
    }

    [Fact]
    public async Task An_archive_that_is_still_uploading_does_not_count_even_when_the_checksum_is_uploaded()
    {
        github.Respond = _ => Task.FromResult(Json(JsonSerializer.Serialize(new
        {
            tag_name = "v1.2.4",
            prerelease = false,
            draft = false,
            assets = new[]
            {
                new { name = AllAssets[0], state = "new" },
                new { name = AllAssets[1], state = "uploaded" },
                new { name = AllAssets[2], state = "uploaded" },
            },
        })));

        var status = (await Create().CheckNowAsync(TestContext.Current.CancellationToken)).Status;

        status.Error.ShouldBe(AppUpdateErrors.NotReady);
        status.Available.ShouldBeFalse();
    }

    [Fact]
    public async Task The_assets_of_a_release_that_is_not_newer_are_not_checked()
    {
        github.Respond = _ => Task.FromResult(Release("v1.2.3", assets: []));

        var status = (await Create().CheckNowAsync(TestContext.Current.CancellationToken)).Status;

        status.Error.ShouldBe(AppUpdateErrors.None);
        status.Available.ShouldBeFalse();
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task A_rate_limit_is_reported_as_rate_limited_and_not_masked_by_a_later_validation_error(HttpStatusCode code)
    {
        // The body is not a release: a validation of it would say invalid-release, so this pins the order.
        github.Respond = _ => Task.FromResult(RateLimited(status: code));

        var status = (await Create().CheckNowAsync(TestContext.Current.CancellationToken)).Status;

        status.Error.ShouldBe(AppUpdateErrors.RateLimited);
        status.Available.ShouldBeFalse();
        status.LatestTag.ShouldBeNull();
        status.CurrentVersion.ShouldBe("1.2.3");
    }

    [Fact]
    public async Task Another_failure_is_unreachable_and_leaks_nothing_of_the_response()
    {
        github.Respond = _ => Task.FromResult(Json("internal failure at C:\\secret\\path", HttpStatusCode.InternalServerError));

        var status = (await Create().CheckNowAsync(TestContext.Current.CancellationToken)).Status;

        status.Error.ShouldBe(AppUpdateErrors.Unreachable);
        JsonSerializer.Serialize(status).ShouldNotContain("secret");
    }

    [Fact]
    public async Task A_network_failure_is_unreachable()
    {
        github.Respond = _ => throw new HttpRequestException("no route");

        (await Create().CheckNowAsync(TestContext.Current.CancellationToken)).Status.Error.ShouldBe(AppUpdateErrors.Unreachable);
    }

    [Fact]
    public async Task A_timeout_of_the_http_client_is_unreachable_and_not_a_cancellation()
    {
        github.Respond = _ => throw new TaskCanceledException("the request timed out");

        (await Create().CheckNowAsync(TestContext.Current.CancellationToken)).Status.Error.ShouldBe(AppUpdateErrors.Unreachable);
    }

    [Fact]
    public async Task An_unreadable_release_is_invalid()
    {
        github.Respond = _ => Task.FromResult(Json("not json"));

        (await Create().CheckNowAsync(TestContext.Current.CancellationToken)).Status.Error.ShouldBe(AppUpdateErrors.InvalidRelease);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, AppUpdateErrors.InvalidRelease)]
    [InlineData(HttpStatusCode.Forbidden, AppUpdateErrors.Unreachable)]
    public async Task An_answer_with_an_unknown_charset_ends_as_an_error_and_the_timer_goes_on(HttpStatusCode status, string error)
    {
        github.Respond = _ =>
        {
            var response = Json("{}", status);
            response.Content.Headers.Remove("Content-Type");
            response.Content.Headers.TryAddWithoutValidation("Content-Type", "application/json; charset=made-up");
            return Task.FromResult(response);
        };
        var updates = Create();

        await updates.StartAsync(TestContext.Current.CancellationToken);
        await github.WaitForRequestAsync();
        await clock.WaitForTimerAsync();
        // This call joins the startup check when that still runs.
        (await updates.CheckNowAsync(TestContext.Current.CancellationToken)).Status.Error.ShouldBe(error);

        github.Respond = _ => Task.FromResult(Release("v1.2.4"));
        clock.Advance(TimeSpan.FromHours(4));
        clock.FireTimer();
        await github.WaitForRequestAsync();
        (await updates.CheckNowAsync(TestContext.Current.CancellationToken)).Status.LatestTag.ShouldBe("v1.2.4");
        updates.ExecuteTask.ShouldNotBeNull().IsFaulted.ShouldBeFalse();
    }

    [Fact]
    public async Task The_installed_version_stays_visible_and_the_last_good_result_stays_when_a_later_check_fails()
    {
        github.Respond = _ => Task.FromResult(Release("v1.2.4"));
        var updates = Create();
        updates.Current.Error.ShouldBe(AppUpdateErrors.NotChecked);
        updates.Current.CurrentVersion.ShouldBe("1.2.3");
        await updates.CheckNowAsync(TestContext.Current.CancellationToken);

        clock.Advance(Interval);
        github.Respond = _ => Task.FromResult(Json("down", HttpStatusCode.BadGateway));
        var status = (await updates.CheckNowAsync(TestContext.Current.CancellationToken)).Status;

        status.Error.ShouldBe(AppUpdateErrors.Unreachable);
        status.CurrentVersion.ShouldBe("1.2.3");
        status.LatestTag.ShouldBe("v1.2.4");
        status.Available.ShouldBeTrue();
    }

    [Fact]
    public async Task A_second_caller_within_the_interval_gets_the_existing_result_without_a_github_call()
    {
        github.Respond = _ => Task.FromResult(Release("v1.2.4"));
        var updates = Create();

        var first = await updates.CheckNowAsync(TestContext.Current.CancellationToken);
        clock.Advance(Interval - TimeSpan.FromSeconds(1));
        var second = await updates.CheckNowAsync(TestContext.Current.CancellationToken);

        github.Calls.ShouldBe(1);
        first.Fresh.ShouldBeTrue();
        second.Fresh.ShouldBeFalse();
        second.Status.ShouldBe(first.Status);
    }

    [Fact]
    public async Task After_the_interval_the_next_caller_checks_again()
    {
        github.Respond = _ => Task.FromResult(Release("v1.2.4"));
        var updates = Create();

        await updates.CheckNowAsync(TestContext.Current.CancellationToken);
        clock.Advance(Interval);
        var second = await updates.CheckNowAsync(TestContext.Current.CancellationToken);

        github.Calls.ShouldBe(2);
        second.Fresh.ShouldBeTrue();
    }

    [Fact]
    public async Task A_failed_attempt_starts_the_interval_too()
    {
        github.Respond = _ => Task.FromResult(Json("down", HttpStatusCode.ServiceUnavailable));
        var updates = Create();

        await updates.CheckNowAsync(TestContext.Current.CancellationToken);
        clock.Advance(TimeSpan.FromMinutes(1));
        var second = await updates.CheckNowAsync(TestContext.Current.CancellationToken);

        github.Calls.ShouldBe(1);
        second.Fresh.ShouldBeFalse();
        second.Status.Error.ShouldBe(AppUpdateErrors.Unreachable);
    }

    [Fact]
    public async Task A_rate_limit_extends_the_interval_to_the_reset_time()
    {
        github.Respond = _ => Task.FromResult(RateLimited(clock.GetUtcNow().AddMinutes(40)));
        var updates = Create();

        await updates.CheckNowAsync(TestContext.Current.CancellationToken);
        clock.Advance(TimeSpan.FromMinutes(39));
        (await updates.CheckNowAsync(TestContext.Current.CancellationToken)).Fresh.ShouldBeFalse();
        github.Calls.ShouldBe(1);

        clock.Advance(TimeSpan.FromMinutes(1));
        github.Respond = _ => Task.FromResult(Release("v1.2.4"));
        (await updates.CheckNowAsync(TestContext.Current.CancellationToken)).Fresh.ShouldBeTrue();
        github.Calls.ShouldBe(2);
    }

    [Fact]
    public async Task A_reset_time_sooner_than_the_interval_does_not_shorten_it()
    {
        github.Respond = _ => Task.FromResult(RateLimited(clock.GetUtcNow().AddMinutes(2)));
        var updates = Create();

        await updates.CheckNowAsync(TestContext.Current.CancellationToken);
        clock.Advance(TimeSpan.FromMinutes(5));
        await updates.CheckNowAsync(TestContext.Current.CancellationToken);

        github.Calls.ShouldBe(1);
    }

    [Fact]
    public async Task Setting_the_system_clock_backwards_does_not_suppress_the_check_after_the_interval()
    {
        github.Respond = _ => Task.FromResult(Release("v1.2.4"));
        var updates = Create();
        await updates.CheckNowAsync(TestContext.Current.CancellationToken);

        clock.SetUtc(clock.GetUtcNow().AddDays(-3));
        clock.Advance(Interval, utcToo: false);
        await updates.CheckNowAsync(TestContext.Current.CancellationToken);

        github.Calls.ShouldBe(2);
    }

    [Fact]
    public async Task Setting_the_system_clock_forwards_does_not_skip_the_interval()
    {
        github.Respond = _ => Task.FromResult(Release("v1.2.4"));
        var updates = Create();
        await updates.CheckNowAsync(TestContext.Current.CancellationToken);

        clock.SetUtc(clock.GetUtcNow().AddDays(3));
        await updates.CheckNowAsync(TestContext.Current.CancellationToken);

        github.Calls.ShouldBe(1);
    }

    [Fact]
    public async Task Callers_that_arrive_while_a_check_runs_join_it()
    {
        var release = new TaskCompletionSource<HttpResponseMessage>();
        github.Respond = _ => release.Task;
        var updates = Create();

        var a = updates.CheckNowAsync(TestContext.Current.CancellationToken);
        await github.WaitForRequestAsync();
        var b = updates.CheckNowAsync(TestContext.Current.CancellationToken);
        release.SetResult(Release("v1.2.4"));
        var results = await Task.WhenAll(a, b);

        github.Calls.ShouldBe(1);
        results.ShouldAllBe(r => r.Fresh && r.Status.Available);
    }

    [Fact]
    public async Task A_caller_that_leaves_does_not_cancel_the_check()
    {
        var release = new TaskCompletionSource<HttpResponseMessage>();
        github.Respond = _ => release.Task;
        var updates = Create();
        using var leaving = new CancellationTokenSource();

        var leaver = updates.CheckNowAsync(leaving.Token);
        await github.WaitForRequestAsync();
        await leaving.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => leaver);
        release.SetResult(Release("v1.2.4"));

        var later = await updates.CheckNowAsync(TestContext.Current.CancellationToken);
        github.Calls.ShouldBe(1);
        later.Status.Available.ShouldBeTrue();
        later.Status.Error.ShouldBe(AppUpdateErrors.None);
    }

    [Fact]
    public async Task A_source_install_makes_no_github_call()
    {
        github.Respond = _ => throw new InvalidOperationException("must not be called");
        var updates = Create(isInstalled: false);

        var result = await updates.CheckNowAsync(TestContext.Current.CancellationToken);

        github.Calls.ShouldBe(0);
        result.Fresh.ShouldBeFalse();
        result.Status.Error.ShouldBe(AppUpdateErrors.SourceInstall);
        result.Status.Available.ShouldBeFalse();
        result.Status.CurrentVersion.ShouldBe("1.2.3");
        updates.Current.Error.ShouldBe(AppUpdateErrors.SourceInstall);
    }

    [Theory]
    [InlineData("v٣.٣.٣")]
    [InlineData("v1.2.3000000000")]
    [InlineData("v2147483648.0.0")]
    public async Task A_tag_with_other_digits_or_an_oversized_part_is_an_invalid_release_on_every_path(string tag)
    {
        github.Respond = _ => Task.FromResult(Release(tag));
        var updates = Create();

        // The live check answers instead of throwing.
        var live = await updates.CheckNowAsync(TestContext.Current.CancellationToken);
        live.Status.Error.ShouldBe(AppUpdateErrors.InvalidRelease);
        live.Status.Available.ShouldBeFalse();
        live.Status.LatestTag.ShouldBeNull();

        // The startup check and the four-hour timer ask the same way and must survive it.
        await updates.StartAsync(TestContext.Current.CancellationToken);
        await clock.WaitForTimerAsync();
        clock.Advance(TimeSpan.FromHours(4), utcToo: false);
        clock.FireTimer();
        await github.WaitForRequestAsync();
        await Task.Delay(100, TestContext.Current.CancellationToken);

        updates.Current.Error.ShouldBe(AppUpdateErrors.InvalidRelease);
        (await updates.CheckNowAsync(TestContext.Current.CancellationToken)).Status.Error.ShouldBe(AppUpdateErrors.InvalidRelease);
    }

    [Fact]
    public async Task A_source_install_makes_no_call_at_startup_either()
    {
        github.Respond = _ => throw new InvalidOperationException("must not be called");
        var updates = Create(isInstalled: false);

        await updates.StartAsync(TestContext.Current.CancellationToken);
        await Task.Delay(200, TestContext.Current.CancellationToken);

        github.Calls.ShouldBe(0);
        clock.TimersCreated.ShouldBe(0);
    }

    [Fact]
    public async Task The_startup_check_starts_the_interval_and_the_four_hour_timer_survives_a_clock_set_backwards()
    {
        github.Respond = _ => Task.FromResult(Release("v1.2.4"));
        var updates = Create();

        await updates.StartAsync(TestContext.Current.CancellationToken);
        await github.WaitForRequestAsync();
        await clock.WaitForTimerAsync();

        // The request has arrived, but the startup check may still be running. A manual check then joins it and shares its fresh result,
        // so the first call only waits for the end of the startup check (#604).
        await updates.CheckNowAsync(TestContext.Current.CancellationToken);
        (await updates.CheckNowAsync(TestContext.Current.CancellationToken)).Fresh.ShouldBeFalse();
        github.Calls.ShouldBe(1);

        clock.SetUtc(clock.GetUtcNow().AddDays(-3));
        clock.Advance(TimeSpan.FromHours(4), utcToo: false);
        clock.FireTimer();
        await github.WaitForRequestAsync();

        github.Calls.ShouldBe(2);
        clock.TimerPeriod.ShouldBe(TimeSpan.FromHours(4));
    }

    public async ValueTask DisposeAsync()
    {
        if (sut is not null)
        {
            await sut.StopAsync(CancellationToken.None);
            sut.Dispose();
        }
    }

    private sealed class FakeGitHub : HttpMessageHandler
    {
        private readonly SemaphoreSlim requested = new(0);
        private int calls;

        public int Calls => Volatile.Read(ref calls);

        public Func<HttpRequestMessage, Task<HttpResponseMessage>> Respond { get; set; } = _ => throw new InvalidOperationException("no response set");

        public Task WaitForRequestAsync() => requested.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken)
            .ContinueWith(t => t.Result ? 0 : throw new TimeoutException("no GitHub request arrived"), TaskScheduler.Default);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref calls);
            requested.Release();
            return await Respond(request);
        }
    }

    private sealed class FakeFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false) { BaseAddress = new Uri("https://api.github.com/") };
    }

    private sealed class FakeVersion(string value) : IInstalledVersion
    {
        public string Value { get; } = value;
    }

    private sealed class FakeLayout(bool isInstalled) : IInstallLayout
    {
        public bool IsInstalled { get; } = isInstalled;

        public string AppPath => "app";

        public string ToolsPath => "tools";
    }

    /// <summary>A clock with a monotonic timestamp and a wall clock that can be set independently, and one controllable timer.</summary>
    private sealed class FakeClock : TimeProvider
    {
        private long timestamp = 1_000;
        private DateTimeOffset utc = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
        private FakeTimer? timer;
        private readonly SemaphoreSlim timerCreated = new(0);

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public int TimersCreated { get; private set; }

        public TimeSpan TimerPeriod { get; private set; }

        public override long GetTimestamp() => Interlocked.Read(ref timestamp);

        public override DateTimeOffset GetUtcNow() => utc;

        public void SetUtc(DateTimeOffset value) => utc = value;

        public void Advance(TimeSpan by, bool utcToo = true)
        {
            Interlocked.Add(ref timestamp, by.Ticks);
            if (utcToo) { utc += by; }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            TimersCreated++;
            TimerPeriod = period;
            timer = new FakeTimer(callback, state);
            timerCreated.Release();
            return timer;
        }

        public Task WaitForTimerAsync() => timerCreated.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken)
            .ContinueWith(t => t.Result ? 0 : throw new TimeoutException("no timer was created"), TaskScheduler.Default);

        public void FireTimer() => timer!.Fire();
    }

    private sealed class FakeTimer(TimerCallback callback, object? state) : ITimer
    {
        public void Fire() => callback(state);

        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
