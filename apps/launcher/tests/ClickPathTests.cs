using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Shouldly;
using Xunit;

namespace SessionInsights.Open.Tests;

// The click path in the order of its checks, with every outside effect injected.
[Collection("Console output")]
public sealed class ClickPathTests
{
    private const string AppFolder = @"C:\Apps\SessionInsights";
    private static readonly string Own = Path.Combine(AppFolder, "SessionInsights.Open.exe");
    private const string Temp = @"C:\Users\someone\AppData\Local\Temp\";
    private const string Link = "session-insights:open?page=sessions";
    private const string Guid = "0f8fad5b-d9cb-469f-a165-70867728950e";
    private const string StartupPage = "file:///C:/Apps/SessionInsights/wwwroot/starting.html#port=5180";

    private static readonly string ValidToken = LauncherVectors.Token;

    private sealed class FakeLock(Fixture fixture) : IClickLock
    {
        public LockResult TryAcquire()
        {
            fixture.Events.Add("lock");
            return fixture.LockOutcome;
        }

        public void Release() => fixture.Events.Add("release");
    }

    // A real lock that waits out a holder thread that Windows has not yet torn down, and keeps the outcome.
    private sealed class WaitingLock(ClickLock inner) : IClickLock
    {
        public LockResult? Outcome { get; private set; }

        public LockResult TryAcquire()
        {
            var result = ClickLockTests.AcquireWhenNotBusy(inner);
            Outcome = result;
            return result;
        }

        public void Release() => inner.Release();
    }

    private sealed class Fixture
    {
        private readonly Queue<ListenerState> listenerStates = new();
        private readonly HashSet<string> throwing = [];

        public List<string> Events { get; } = [];
        public List<ProcessStartInfo> Started { get; } = [];
        public List<TimeSpan> Holds { get; } = [];
        public List<int> Threads { get; } = [];
        public LockResult LockOutcome { get; set; } = LockResult.Acquired;
        public bool Healthy { get; set; } = true;
        public string? TokenFile { get; set; } = ValidToken;

        // The listener states the checks see, in order; the last one repeats.
        public Fixture Listener(params ListenerState[] states)
        {
            foreach (var state in states)
            {
                listenerStates.Enqueue(state);
            }

            return this;
        }

        public Fixture Throwing(params string[] seams)
        {
            foreach (var seam in seams)
            {
                throwing.Add(seam);
            }

            return this;
        }

        public ClickPath Create(IClickLock? clickLock = null) => new(clickLock ?? new FakeLock(this), Seams(), Temp);

        public ClickSeams Seams() => new(
            ReadListener: () =>
            {
                Record("listener");
                return listenerStates.Count > 1 ? listenerStates.Dequeue() : listenerStates.Count == 1 ? listenerStates.Peek() : ListenerState.Installed;
            },
            Health: () =>
            {
                Record("health");
                return Healthy;
            },
            ReadTokenFile: () =>
            {
                Record("token");
                return TokenFile;
            },
            Start: info =>
            {
                Record("start");
                Started.Add(info);
            },
            Hold: time =>
            {
                Record("hold");
                Holds.Add(time);
            });

        private void Record(string seam)
        {
            Events.Add(seam);
            Threads.Add(Environment.CurrentManagedThreadId);
            if (throwing.Contains(seam))
            {
                throw new InvalidOperationException("seam " + seam + " failed");
            }
        }
    }

    private static string Raw(string link) => $"\"{Own}\" \"{link}\"";

    private static int Run(Fixture fixture, string link = Link) => fixture.Create().Run([link], Raw(link), Own);

    [Fact]
    public void The_checks_run_in_order_and_the_token_is_read_only_after_the_re_check()
    {
        var fixture = new Fixture().Listener(ListenerState.Installed);

        Run(fixture).ShouldBe(0);

        fixture.Events.ShouldBe(["lock", "listener", "health", "listener", "token", "start", "hold", "release"]);
        fixture.Started.ShouldHaveSingleItem().FileName.ShouldBe($"http://127.0.0.1:5180/sessions#token={ValidToken}");
    }

    [Fact]
    public void The_browser_is_started_through_the_shell_with_the_temp_folder_as_its_working_directory()
    {
        var fixture = new Fixture();

        Run(fixture);

        var info = fixture.Started.ShouldHaveSingleItem();
        info.UseShellExecute.ShouldBeTrue();
        info.WorkingDirectory.ShouldBe(Temp);
        info.WorkingDirectory.ShouldNotStartWith(AppFolder);
        info.Arguments.ShouldBeEmpty();
        info.ArgumentList.ShouldBeEmpty();
    }

    [Fact]
    public void A_re_check_that_finds_another_process_opens_nothing_and_reads_no_token()
    {
        var fixture = new Fixture().Listener(ListenerState.Installed, ListenerState.Other);

        Run(fixture).ShouldBe(1);

        fixture.Events.ShouldBe(["lock", "listener", "health", "listener", "release"]);
        fixture.Started.ShouldBeEmpty();
    }

    [Fact]
    public void Another_process_at_the_first_check_opens_nothing_and_asks_nothing_else()
    {
        var fixture = new Fixture().Listener(ListenerState.Other);

        Run(fixture).ShouldBe(1);

        fixture.Events.ShouldBe(["lock", "listener", "release"]);
    }

    [Fact]
    public void Nothing_listening_opens_the_startup_page_without_a_probe_or_a_token_read()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The startup address is a Windows path.");
        var fixture = new Fixture().Listener(ListenerState.None);

        Run(fixture).ShouldBe(0);

        fixture.Events.ShouldBe(["lock", "listener", "start", "hold", "release"]);
        fixture.Started.ShouldHaveSingleItem().FileName.ShouldBe(StartupPage);
    }

    [Fact]
    public void An_installed_server_that_does_not_answer_the_probe_opens_the_startup_page_without_a_token_read()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The startup address is a Windows path.");
        var fixture = new Fixture { Healthy = false }.Listener(ListenerState.Installed);

        Run(fixture).ShouldBe(0);

        fixture.Events.ShouldBe(["lock", "listener", "health", "start", "hold", "release"]);
        fixture.Started.ShouldHaveSingleItem().FileName.ShouldBe(StartupPage);
    }

    [Fact]
    public void A_re_check_that_finds_nothing_opens_the_startup_page_without_a_token_read()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The startup address is a Windows path.");
        var fixture = new Fixture().Listener(ListenerState.Installed, ListenerState.None);

        Run(fixture).ShouldBe(0);

        fixture.Events.ShouldBe(["lock", "listener", "health", "listener", "start", "hold", "release"]);
        fixture.Started.ShouldHaveSingleItem().FileName.ShouldBe(StartupPage);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not a token")]
    [InlineData("")]
    public void A_missing_or_invalid_token_opens_the_page_without_a_fragment(string? tokenFile)
    {
        var fixture = new Fixture { TokenFile = tokenFile };

        Run(fixture).ShouldBe(0);

        fixture.Started.ShouldHaveSingleItem().FileName.ShouldBe("http://127.0.0.1:5180/sessions");
    }

    [Fact]
    public void A_token_file_with_a_trailing_line_break_gives_the_trimmed_token()
    {
        var fixture = new Fixture { TokenFile = ValidToken + "\r\n" };

        Run(fixture);

        fixture.Started.ShouldHaveSingleItem().FileName.ShouldEndWith("#token=" + ValidToken);
    }

    [Theory]
    [InlineData("session-insights:open?page=settings", "http://127.0.0.1:5180/settings")]
    [InlineData("session-insights:open?page=changelog", "http://127.0.0.1:5180/changelog")]
    [InlineData("session-insights:open?page=session/" + Guid, "http://127.0.0.1:5180/sessions/" + Guid)]
    public void The_route_comes_from_fixed_text_for_the_page(string link, string expectedStart)
    {
        var fixture = new Fixture();

        Run(fixture, link).ShouldBe(0);

        fixture.Started.ShouldHaveSingleItem().FileName.ShouldBe(expectedStart + "#token=" + ValidToken);
    }

    [Fact]
    public void The_changelog_startup_page_names_the_changelog()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The startup address is a Windows path.");
        var fixture = new Fixture().Listener(ListenerState.None);

        Run(fixture, "session-insights:open?page=changelog");

        fixture.Started.ShouldHaveSingleItem().FileName.ShouldBe(StartupPage + "&path=changelog");
    }

    [Fact]
    public void The_browser_is_started_once_and_the_hold_comes_after_it_and_lasts_about_three_seconds()
    {
        var fixture = new Fixture();

        Run(fixture);

        fixture.Events.Count(item => item == "start").ShouldBe(1);
        fixture.Events.IndexOf("hold").ShouldBeGreaterThan(fixture.Events.IndexOf("start"));
        fixture.Events.IndexOf("release").ShouldBeGreaterThan(fixture.Events.IndexOf("hold"));
        fixture.Holds.ShouldHaveSingleItem().ShouldBeInRange(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Every_effect_runs_on_the_thread_that_holds_the_lock()
    {
        var fixture = new Fixture();

        Run(fixture);

        fixture.Threads.ShouldNotBeEmpty();
        fixture.Threads.Distinct().ShouldBe([Environment.CurrentManagedThreadId]);
    }

    [Fact]
    public void A_lock_that_another_instance_holds_does_nothing()
    {
        var fixture = new Fixture { LockOutcome = LockResult.Busy };

        Run(fixture).ShouldBe(1);

        fixture.Events.ShouldBe(["lock"]);
    }

    [Fact]
    public void An_abandoned_lock_is_refused_and_released()
    {
        var fixture = new Fixture { LockOutcome = LockResult.Abandoned };

        Run(fixture).ShouldBe(1);

        fixture.Events.ShouldBe(["lock", "release"]);
        fixture.Started.ShouldBeEmpty();
    }

    [Fact]
    public void A_listener_lookup_that_throws_opens_nothing_and_releases_the_lock()
    {
        var fixture = new Fixture().Throwing("listener");

        Run(fixture).ShouldBe(1);

        fixture.Events.ShouldBe(["lock", "listener", "release"]);
    }

    [Fact]
    public void A_re_check_that_throws_opens_nothing_and_reads_no_token()
    {
        var fixture = new Fixture();
        var calls = 0;
        var seams = fixture.Seams() with
        {
            ReadListener = () =>
            {
                fixture.Events.Add("listener");
                return ++calls == 1 ? ListenerState.Installed : throw new InvalidOperationException("table failed");
            },
        };

        new ClickPath(new FakeLock(fixture), seams, Temp).Run([Link], Raw(Link), Own).ShouldBe(1);

        fixture.Events.ShouldNotContain("token");
        fixture.Started.ShouldBeEmpty();
    }

    [Fact]
    public void A_probe_that_throws_counts_as_no_answer_and_opens_the_startup_page_without_a_token_read()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The startup address is a Windows path.");
        var fixture = new Fixture().Throwing("health");

        Run(fixture).ShouldBe(0);

        fixture.Events.ShouldNotContain("token");
        fixture.Started.ShouldHaveSingleItem().FileName.ShouldBe(StartupPage);
    }

    [Fact]
    public void A_token_read_that_throws_opens_the_page_without_a_fragment()
    {
        var fixture = new Fixture().Throwing("token");

        Run(fixture).ShouldBe(0);

        fixture.Started.ShouldHaveSingleItem().FileName.ShouldBe("http://127.0.0.1:5180/sessions");
    }

    [Theory]
    [InlineData("listener")]
    [InlineData("health")]
    [InlineData("token")]
    [InlineData("start")]
    [InlineData("hold")]
    public void No_exception_from_an_effect_leaves_the_click_path_and_the_lock_is_released(string seam)
    {
        var fixture = new Fixture().Throwing(seam);

        Should.NotThrow(() => Run(fixture));

        fixture.Events.Last().ShouldBe("release");
    }

    [Fact]
    public void A_start_that_throws_returns_one_and_writes_nothing_to_the_console()
    {
        var fixture = new Fixture();
        var seams = fixture.Seams() with
        {
            Start = info => throw new System.ComponentModel.Win32Exception("cannot start " + info.FileName),
        };
        var output = new StringWriter();
        var error = new StringWriter();
        var previousOut = Console.Out;
        var previousError = Console.Error;
        Console.SetOut(output);
        Console.SetError(error);
        try
        {
            new ClickPath(new FakeLock(fixture), seams, Temp).Run([Link], Raw(Link), Own).ShouldBe(1);
        }
        finally
        {
            Console.SetOut(previousOut);
            Console.SetError(previousError);
        }

        output.ToString().ShouldBeEmpty();
        error.ToString().ShouldBeEmpty();
    }

    public static IEnumerable<object[]> RefusedInvocations()
    {
        var overlong = LinkRule.Prefix + new string('a', 120);
        yield return [new string[0], Raw(Link)];
        yield return [new[] { Link, "extra" }, Raw(Link) + " \"extra\""];
        yield return [new[] { Link }, $"\"{Own}\" \"{Link}\" \"extra\""];
        yield return [new[] { "session-insights:open?page=settings" }, Raw(Link)];
        yield return [new[] { "session-insights:open?page=sessions\"" }, Raw("session-insights:open?page=sessions\"")];
        yield return [new[] { "session-insights:open?page=sessions x" }, Raw("session-insights:open?page=sessions x")];
        yield return [new[] { "session-insights:open?page=sessions%41" }, Raw("session-insights:open?page=sessions%41")];
        yield return [new[] { @"session-insights:open?page=sessions\x" }, Raw(@"session-insights:open?page=sessions\x")];
        yield return [new[] { overlong }, Raw(overlong)];
        yield return [new[] { Link }, $"\"C:\\Other\\SessionInsights.Open.exe\" \"{Link}\""];
        yield return [new[] { Link }, Link];
        yield return [new[] { "-File" }, Raw("-File")];
        yield return [new[] { "-Command" }, Raw("-Command")];
        yield return [new[] { "session-insights:open?page=Sessions" }, Raw("session-insights:open?page=Sessions")];
        yield return [new[] { "session-insights:open?page=sessions&port=1" }, Raw("session-insights:open?page=sessions&port=1")];
        yield return [new[] { "session-insights:other?page=sessions" }, Raw("session-insights:other?page=sessions")];
        yield return [new[] { "" }, Raw("")];
        yield return [new[] { Link + ".." }, Raw(Link + "..")];
        yield return [new[] { Link, "-File" }, $"{Raw(Link)} -File"];
        yield return [new[] { Link }, $"\"{Own}\" {Link}"];
        yield return [new[] { Link }, $"{Raw(Link)} -Command calc"];
    }

    [Fact]
    public void A_missing_own_path_takes_no_lock_looks_at_no_listener_and_opens_nothing()
    {
        var fixture = new Fixture();

        fixture.Create().Run([Link], Raw(Link), string.Empty).ShouldBe(1);

        fixture.Events.ShouldBeEmpty();
        fixture.Started.ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(RefusedInvocations))]
    public void A_refused_invocation_takes_no_lock_looks_at_no_listener_and_opens_nothing(string[] args, string raw)
    {
        var fixture = new Fixture();

        fixture.Create().Run(args, raw, Own).ShouldBe(1);

        fixture.Events.ShouldBeEmpty();
        fixture.Started.ShouldBeEmpty();
    }

    [Fact]
    public async Task Concurrent_invocations_that_share_the_lock_start_the_browser_once()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows named mutex.");
        const int Invocations = 8;
        var name = @"Local\SessionInsights.Tests." + System.Guid.NewGuid().ToString("N");
        var starts = 0;
        var refusedFinished = new CountdownEvent(Invocations - 1);
        var barrier = new Barrier(Invocations);
        var exits = new int[Invocations];

        var tasks = Enumerable.Range(0, Invocations).Select(index => Task.Factory.StartNew(
            () =>
            {
                var seams = new Fixture().Seams() with
                {
                    Start = _ => Interlocked.Increment(ref starts),
                    // The one holder waits until every other invocation has been refused.
                    Hold = _ => refusedFinished.Wait(TimeSpan.FromSeconds(20)),
                };
                barrier.SignalAndWait(TimeSpan.FromSeconds(20));
                exits[index] = new ClickPath(new ClickLock(name), seams, Temp).Run([Link], Raw(Link), Own);
                if (exits[index] != 0)
                {
                    refusedFinished.Signal();
                }
            },
            TestContext.Current.CancellationToken,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default)).ToArray();
        await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        starts.ShouldBe(1);
        exits.Count(exit => exit == 0).ShouldBe(1);
        exits.Count(exit => exit == 1).ShouldBe(Invocations - 1);
    }

    [Fact]
    public void An_abandoned_lock_refuses_one_click_and_the_next_click_works()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows named mutex.");
        var name = @"Local\SessionInsights.Tests." + System.Guid.NewGuid().ToString("N");
        // The holder stays referenced until the end: if it were collected, Windows would remove the mutex and nothing
        // would be abandoned.
        var holder = new ClickLock(name);
        ClickLockTests.OnNewThread(() => holder.TryAcquire()).ShouldBe(LockResult.Acquired);
        var fixture = new Fixture();

        // The first click waits until the mutex is abandoned; the recorded outcome shows that this refused it, not Busy.
        var firstLock = new WaitingLock(new ClickLock(name));
        new ClickPath(firstLock, fixture.Seams(), Temp).Run([Link], Raw(Link), Own).ShouldBe(1);
        firstLock.Outcome.ShouldBe(LockResult.Abandoned);
        fixture.Started.ShouldBeEmpty();

        new ClickPath(new ClickLock(name), fixture.Seams(), Temp).Run([Link], Raw(Link), Own).ShouldBe(0);
        fixture.Started.ShouldHaveSingleItem();
        GC.KeepAlive(holder);
    }
}

[CollectionDefinition("Console output", DisableParallelization = true)]
public sealed class ConsoleOutputCollection;
