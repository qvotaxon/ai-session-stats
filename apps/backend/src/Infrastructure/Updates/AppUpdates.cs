using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SessionInsights.Application.Common;

namespace SessionInsights.Infrastructure.Updates;

/// <summary>
/// The only component that asks GitHub for the latest stable release (ADR-0024): at startup, every four hours and on a live
/// request. One completed attempt, successful or not, starts a shared 15-minute interval in which nobody makes a GitHub call.
/// The interval is measured on the monotonic clock, so setting the system clock changes nothing. It lives in memory, so a
/// restart resets it. The check runs on the server's own cancellation token, never on a caller's.
/// </summary>
internal sealed class AppUpdates(
    IHttpClientFactory httpClients,
    IInstalledVersion installed,
    IInstallLayout layout,
    TimeProvider clock,
    ILogger<AppUpdates> logger) : BackgroundService, IAppUpdates
{
    public const string ClientName = "AppUpdates";
    public const string ReleaseUri = "repos/qvotaxon/ai-session-stats/releases/latest";

    private static readonly TimeSpan MinimumInterval = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan MaximumInterval = TimeSpan.FromHours(1);
    private static readonly TimeSpan TimerPeriod = TimeSpan.FromHours(4);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private readonly Lock gate = new();
    private readonly CancellationTokenSource shutdown = new();
    private Task<AppUpdateCheckResult>? running;
    private bool hasCompleted;
    private long lastCompleted;
    private TimeSpan interval = MinimumInterval;
    private string error = AppUpdateErrors.NotChecked;
    private DateTimeOffset? checkedAt;
    private (string Version, string Tag, bool Available)? lastGood;

    public AppUpdateStatus Current
    {
        get
        {
            lock (gate) { return Snapshot(); }
        }
    }

    public Task<AppUpdateCheckResult> CheckNowAsync(CancellationToken cancellationToken)
    {
        Task<AppUpdateCheckResult> check;
        lock (gate)
        {
            if (!layout.IsInstalled)
            {
                return Task.FromResult(new AppUpdateCheckResult(Snapshot(AppUpdateErrors.SourceInstall), Fresh: false));
            }

            if (running is not null)
            {
                check = running;
            }
            else if (hasCompleted && clock.GetElapsedTime(lastCompleted) < interval)
            {
                return Task.FromResult(new AppUpdateCheckResult(Snapshot(), Fresh: false));
            }
            else if (!AppUpdateRules.IsInstalledVersion(installed.Value))
            {
                return Task.FromResult(new AppUpdateCheckResult(Snapshot(AppUpdateErrors.InvalidRelease), Fresh: false));
            }
            else
            {
                check = running = Task.Run(() => RunCheckAsync(shutdown.Token), CancellationToken.None);
            }
        }

        return check.WaitAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!layout.IsInstalled) { return; }

        using var timer = new PeriodicTimer(TimerPeriod, clock);
        try
        {
            do
            {
                await CheckNowAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await shutdown.CancelAsync();
        await base.StopAsync(cancellationToken);
    }

    private AppUpdateStatus Snapshot(string? errorOverride = null) =>
        new(installed.Value, lastGood?.Version, lastGood?.Tag, lastGood?.Available ?? false,
            errorOverride ?? (layout.IsInstalled ? error : AppUpdateErrors.SourceInstall), checkedAt);

    private async Task<AppUpdateCheckResult> RunCheckAsync(CancellationToken token)
    {
        try
        {
            var outcome = await AskGitHubAsync(token);
            lock (gate)
            {
                error = outcome.Error;
                checkedAt = clock.GetUtcNow();
                interval = outcome.Interval;
                if (outcome.Latest is { } latest) { lastGood = latest; }
                lastCompleted = clock.GetTimestamp();
                hasCompleted = true;
                return new AppUpdateCheckResult(Snapshot(), Fresh: true);
            }
        }
        finally
        {
            lock (gate) { running = null; }
        }
    }

    private async Task<Outcome> AskGitHubAsync(CancellationToken token)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, ReleaseUri);
            request.Headers.CacheControl = new() { NoCache = true };
            using var client = httpClients.CreateClient(ClientName);
            using var response = await client.SendAsync(request, token);

            if (await IsRateLimitAsync(response, token))
            {
                return new Outcome(AppUpdateErrors.RateLimited, null, RateLimitInterval(response));
            }

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("The update check failed: GitHub answered {StatusCode}", (int)response.StatusCode);
                return Failed(AppUpdateErrors.Unreachable);
            }

            return Evaluate(await ReadReleaseAsync(response, token));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            logger.LogWarning("The update check failed: {ErrorType}", ex.GetType().Name);
            return Failed(AppUpdateErrors.Unreachable);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return Failed(AppUpdateErrors.InvalidRelease);
        }
    }

    // Reading content whose charset .NET does not know throws InvalidOperationException (#917). It is caught at the two reads only, so
    // the same exception from anywhere else still shows a mistake in the code.
    private static async Task<GitHubRelease?> ReadReleaseAsync(HttpResponseMessage response, CancellationToken token)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<GitHubRelease>(JsonOptions, token);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private Outcome Evaluate(GitHubRelease? release)
    {
        if (release is null || release.Prerelease || release.Draft || !AppUpdateRules.IsStableTag(release.TagName))
        {
            return Failed(AppUpdateErrors.InvalidRelease);
        }

        var tag = release.TagName!;
        if (!AppUpdateRules.TryIsAvailable(installed.Value, tag, out var available))
        {
            return Failed(AppUpdateErrors.InvalidRelease);
        }

        if (available && !AppUpdateRules.HasAllAssets((release.Assets ?? []).Select(a => (a.Name, a.State))))
        {
            return Failed(AppUpdateErrors.NotReady);
        }

        return new Outcome(AppUpdateErrors.None, (tag[1..], tag, available), MinimumInterval);
    }

    private static Outcome Failed(string code) => new(code, null, MinimumInterval);

    private static async Task<bool> IsRateLimitAsync(HttpResponseMessage response, CancellationToken token)
    {
        if (response.StatusCode is not (HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests))
        {
            return false;
        }

        if (response.StatusCode == HttpStatusCode.TooManyRequests
            || (response.Headers.TryGetValues("X-RateLimit-Remaining", out var remaining) && remaining.FirstOrDefault() == "0"))
        {
            return true;
        }

        // The body is read only to recognise the rate-limit message; it is never kept or shown.
        try
        {
            var body = await response.Content.ReadAsStringAsync(token);
            return body.Contains("API rate limit exceeded", StringComparison.OrdinalIgnoreCase);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private TimeSpan RateLimitInterval(HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues("X-RateLimit-Reset", out var values)
            && long.TryParse(values.FirstOrDefault(), out var epochSeconds)
            && epochSeconds is > 0 and < 32_503_680_000)
        {
            var untilReset = DateTimeOffset.FromUnixTimeSeconds(epochSeconds) - clock.GetUtcNow();
            return untilReset > MaximumInterval ? MaximumInterval : untilReset > MinimumInterval ? untilReset : MinimumInterval;
        }

        return MinimumInterval;
    }

    private sealed record Outcome(string Error, (string Version, string Tag, bool Available)? Latest, TimeSpan Interval);

    private sealed record GitHubRelease(
        string? TagName,
        bool Prerelease,
        bool Draft,
        List<GitHubAsset>? Assets);

    private sealed record GitHubAsset(string? Name, string? State);
}
