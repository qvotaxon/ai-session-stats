using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Shouldly;
using SessionInsights.Desktop;
using Xunit;

namespace SessionInsights.App.Tests;

// The start verb through its seams: the order of the effects, the update lock, the health wait, and every launch outcome
// of the shared vectors (scripts/tests/fixtures/launcher-vectors.json, the rows the protocol handler also runs).
public sealed class StartPathTests
{
    private const string OwnFolder = @"C:\Apps\SessionInsights";
    private const string Token = "0123456789abcdefghijklmnopqrstuvwxyzABCDEFG";

    // A scripted world. Every seam appends to Log, so a test can read the order; the clock only moves when Wait is called.
    private sealed class World
    {
        public readonly List<string> Log = [];
        public readonly List<string> Opened = [];
        public Func<int, bool> LockHeld = _ => false;
        public Func<int, ListenerState> Listener = _ => ListenerState.Installed;
        public Func<int, bool> Healthy = _ => true;
        public Func<string?> TokenFile = () => Token + "\r\n";
        public Action<string> StartTask = _ => { };
        public int LockReads;
        public int ListenerReads;
        public int HealthProbes;
        public int TokenReads;
        public long Now;
        public int Waits;

        public StartPath Build() => new(
            new StartSeams(
                () => { Log.Add("lock"); return LockHeld(LockReads++); },
                name => { Log.Add("task " + name); StartTask(name); },
                () => { Log.Add("listener"); return Listener(ListenerReads++); },
                () => { Log.Add("health"); return Healthy(HealthProbes++); },
                () => { Log.Add("token"); TokenReads++; return TokenFile(); },
                address => { Log.Add("open"); Opened.Add(address); },
                () => Now,
                interval => { Log.Add("wait"); Waits++; Now += (long)interval.TotalMilliseconds; }),
            OwnFolder);
    }

    private static string StartupAddress() =>
        LaunchTarget.Build(ListenerState.None, false, ListenerState.None, () => null, string.Empty, OwnFolder).Url!;

    [Fact]
    public void The_lock_is_checked_first_and_then_the_server_task_starts_before_the_tray_task()
    {
        var world = new World();

        world.Build().Run().ShouldBe(0);

        world.Log.Take(3).ShouldBe(["lock", "task SessionInsights", "task SessionInsightsTray"]);
        StartPath.TaskNames.ShouldBe(["SessionInsights", "SessionInsightsTray"]);
    }

    [Fact]
    public void The_tasks_start_before_any_listener_lookup_or_open()
    {
        var world = new World();

        world.Build().Run();

        world.Log.IndexOf("task SessionInsightsTray").ShouldBeLessThan(world.Log.IndexOf("listener"));
        world.Log.IndexOf("listener").ShouldBeLessThan(world.Log.IndexOf("open"));
    }

    [Fact]
    public void A_task_that_fails_to_start_does_not_stop_the_dashboard_from_opening()
    {
        var world = new World { StartTask = _ => throw new InvalidOperationException("no such task") };

        world.Build().Run().ShouldBe(0);

        world.Opened.Count.ShouldBe(1);
    }

    [Fact]
    public void While_an_update_holds_the_lock_nothing_is_done_at_all()
    {
        var world = new World { LockHeld = _ => true };

        world.Build().Run().ShouldBe(0);

        world.Log.ShouldBe(["lock"]);
    }

    [Fact]
    public void A_lock_taken_during_the_wait_ends_the_wait_within_a_second_and_opens_nothing_more()
    {
        const int lockTakenAfterWaits = 3;
        var world = new World { Listener = _ => ListenerState.Installed, Healthy = _ => false };
        world.LockHeld = _ => world.Waits >= lockTakenAfterWaits;

        world.Build().Run().ShouldBe(0);

        var elapsedSinceTaken = world.Now - lockTakenAfterWaits * (long)StartPath.PollInterval.TotalMilliseconds;
        elapsedSinceTaken.ShouldBeLessThanOrEqualTo(1000);
        world.Waits.ShouldBe(lockTakenAfterWaits);
        world.Opened.ShouldBe([StartupAddress()]);
        world.TokenReads.ShouldBe(0);
    }

    [Fact]
    public void A_server_that_never_answers_is_waited_for_180_seconds_on_the_monotonic_clock_and_then_left()
    {
        var world = new World { Listener = _ => ListenerState.Installed, Healthy = _ => false };

        world.Build().Run().ShouldBe(0);

        world.Now.ShouldBe(180_000);
        world.Waits.ShouldBe(360);
        StartPath.HealthWait.ShouldBe(TimeSpan.FromSeconds(180));
        // The startup page opened once in the first pass; the timeout opens no second page.
        world.Opened.ShouldBe([StartupAddress()]);
    }

    [Fact]
    public void A_server_that_answers_during_the_wait_gets_the_dashboard_after_the_startup_page()
    {
        var world = new World { Listener = _ => ListenerState.Installed };
        world.Healthy = _ => world.Now >= 5_000;

        world.Build().Run().ShouldBe(0);

        world.Opened.ShouldBe([StartupAddress(), $"http://127.0.0.1:5180/#token={Token}"]);
        world.TokenReads.ShouldBe(1);
    }

    [Fact]
    public void A_server_that_is_not_listening_yet_gets_the_startup_page_then_the_dashboard_once_it_is_up()
    {
        var world = new World();
        world.Listener = _ => world.Now >= 2_000 ? ListenerState.Installed : ListenerState.None;

        world.Build().Run().ShouldBe(0);

        world.Opened.ShouldBe([StartupAddress(), $"http://127.0.0.1:5180/#token={Token}"]);
    }

    [Fact]
    public void While_another_process_holds_the_port_nothing_is_opened_and_nothing_is_probed()
    {
        var world = new World { Listener = _ => ListenerState.Other };

        world.Build().Run().ShouldBe(0);

        world.Opened.ShouldBeEmpty();
        world.HealthProbes.ShouldBe(0);
        world.TokenReads.ShouldBe(0);
        world.Waits.ShouldBe(0);
    }

    [Fact]
    public void A_server_that_answers_after_the_wait_but_is_gone_at_the_second_check_gets_the_startup_page_twice_and_no_token_read()
    {
        var world = new World();
        var answers = 0;
        world.Healthy = _ =>
        {
            var ok = world.Now >= 1_000;
            if (ok)
            {
                answers++;
            }

            return ok;
        };
        world.Listener = _ => answers >= 2 ? ListenerState.None : ListenerState.Installed;

        world.Build().Run().ShouldBe(0);

        world.Opened.ShouldBe([StartupAddress(), StartupAddress()]);
        world.TokenReads.ShouldBe(0);
    }

    [Fact]
    public void Another_process_taking_the_port_during_the_wait_ends_it_without_a_probe_or_a_second_page()
    {
        var world = new World();
        world.Listener = _ => world.Now >= 1_000 ? ListenerState.Other : ListenerState.None;

        world.Build().Run().ShouldBe(0);

        world.Opened.ShouldBe([StartupAddress()]);
        world.HealthProbes.ShouldBe(0);
        world.TokenReads.ShouldBe(0);
    }

    [Fact]
    public void A_failed_listener_lookup_reads_as_another_process()
    {
        var world = new World { Listener = _ => throw new InvalidOperationException("lookup failed") };

        world.Build().Run().ShouldBe(0);

        world.Opened.ShouldBeEmpty();
        world.HealthProbes.ShouldBe(0);
    }

    [Fact]
    public void A_failed_health_probe_reads_as_a_server_that_is_not_up()
    {
        var world = new World { Healthy = _ => throw new InvalidOperationException("probe failed") };

        world.Build().Run().ShouldBe(0);

        world.Opened.ShouldBe([StartupAddress()]);
        world.TokenReads.ShouldBe(0);
    }

    [Fact]
    public void The_token_is_read_only_after_the_health_answer_and_a_second_listener_check()
    {
        var world = new World();

        world.Build().Run().ShouldBe(0);

        var log = world.Log;
        var tokenAt = log.IndexOf("token");
        log.Take(tokenAt).ToList().ShouldBe(
            ["lock", "task SessionInsights", "task SessionInsightsTray", "listener", "health", "listener"]);
        log.Skip(tokenAt).ShouldBe(["token", "open"]);
    }

    public static IEnumerable<object[]> OutcomeRows =>
        Rows().Select((row, index) => new object[] { index });

    // Every combination of first listener, health, second listener and token file the shared vectors list, on the route
    // sessions: the Start Menu entry has no page, so its address has the dashboard root where the row has /sessions.
    private static List<JsonElement> Rows() =>
        [.. JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "launcher-vectors.json")))
            .RootElement.GetProperty("outcomes").EnumerateArray().Where(row => row.GetProperty("route").GetString() == "sessions")];

    [Fact]
    public void The_vectors_hold_every_outcome_on_the_sessions_route()
    {
        Rows().Count.ShouldBe(8);
    }

    [Theory]
    [MemberData(nameof(OutcomeRows))]
    public void The_first_open_follows_the_shared_launch_outcome_row(int index)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The startup address is a Windows path.");
        var row = Rows()[index];
        var first = Enum.Parse<ListenerState>(row.GetProperty("first").GetString()!, ignoreCase: true);
        var recheck = Enum.Parse<ListenerState>(row.GetProperty("recheck").GetString()!, ignoreCase: true);
        var tokenState = row.GetProperty("token").GetString();
        var world = new World
        {
            Healthy = _ => row.GetProperty("health").GetString() == "ok",
            TokenFile = () => tokenState switch
            {
                "valid" => Token + "\r\n",
                "invalid" => "not a token",
                _ => null,
            },
        };
        // The first read is the row's first state, the second (only after a healthy answer) its second state; the wait
        // that follows an unfinished first pass sees the first state again.
        world.Listener = reads => reads == 1 && row.GetProperty("health").GetString() == "ok" ? recheck : first;

        world.Build().Run().ShouldBe(0);

        var kind = row.GetProperty("kind").GetString();
        if (kind == "nothing")
        {
            world.Opened.ShouldBeEmpty();
        }
        else
        {
            var url = row.GetProperty("url").GetString()!.Replace("5180/sessions", "5180/", StringComparison.Ordinal);
            world.Opened.First().ShouldBe(url);
        }

        world.TokenReads.ShouldBe(kind == "dashboard" ? 1 : 0);
    }

    [Fact]
    public void The_shared_vectors_hold_the_folder_and_token_these_tests_assume()
    {
        using var vectors = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "launcher-vectors.json")));

        vectors.RootElement.GetProperty("ownFolder").GetString().ShouldBe(OwnFolder);
        vectors.RootElement.GetProperty("token").GetString().ShouldBe(Token);
    }
}
