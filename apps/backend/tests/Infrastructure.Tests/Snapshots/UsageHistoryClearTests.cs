using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Sessions;
using SessionInsights.Infrastructure.Snapshots;
using SessionInsights.Infrastructure.Tests.Consent;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.ClaudeTranscriptRows;
using static SessionInsights.Infrastructure.Tests.TestSupport;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>
/// After a Clear the writer passes the watermark to the readers, and each counted unit is kept or dropped by its own check instant
/// (#551, ADR-0008, amendment of #580 "After a Clear"). These tests run the real readers and the real store. The two invariants of
/// <see cref="WriterScenario"/> are not asserted here: they count every message id in the files, and a Clear drops the units before the
/// watermark on purpose, so each test asserts the stored values itself.
/// </summary>
public sealed class UsageHistoryClearTests
{
    private static readonly TimeSpan Settled = TimeSpan.FromMinutes(30);

    /// <summary>The Clear: 20 December, 10:30 UTC.</summary>
    private static readonly DateTimeOffset Watermark = new(2026, 12, 20, 10, 30, 0, TimeSpan.Zero);

    private static string T(int minute, int hour = 10) => D(20, hour, minute, 12);

    private static async Task ClearAsync(ConsentFixture fx, DateTimeOffset at) =>
        (await fx.Snapshots.ClearAsync(at, CancellationToken.None)).ShouldBe(SnapshotStoreResult.Written);

    [Theory]
    [InlineData("claude")]
    [InlineData("copilot")]
    public async Task Writer_AfterClear_OnlyEventsAtOrAfterWatermark(string source)
    {
        if (source == "claude")
        {
            var s = new WriterScenario();
            await s.GiveHistoryAsync();
            await ClearAsync(s.Fx, Watermark);

            // m1 and the first user turn are before the Clear, m2 is exactly at it, m3 after it.
            s.Main(Settled, Usr(T(0)), Asst(T(10), "m1"), Usr(T(30)), Asst(T(30), "m2"), Asst(T(40), "m3"));
            await s.PassOnlyAsync();

            s.StoredTurns().ShouldBe(2);
            s.Stored().ShouldContain(r => r.Model == null, "the user turn after the Clear has its row");
        }
        else
        {
            var c = new CopilotRig();
            await c.Fx.GiveHistoryAsync();
            await ClearAsync(c.Fx, Watermark);

            c.Write(Start(T(0)), Tool(T(10)), Tool(T(30)), Tool(T(40)));
            await c.Pass.RunAsync(CancellationToken.None);

            c.Stored().Sum(r => r.ToolCalls ?? 0).ShouldBe(2);
        }
    }

    [Fact]
    public async Task Writer_AfterClear_SessionStartedBefore_NoSessionTotal()
    {
        // The session started before the Clear: its cumulative total, which includes what was cleared, is not written.
        var before = new CopilotRig();
        await before.Fx.GiveHistoryAsync();
        await ClearAsync(before.Fx, Watermark);
        before.Write(Start(T(0)), User(T(40)), Shutdown(T(50)));
        await before.Pass.RunAsync(CancellationToken.None);
        before.Stored().ShouldNotBeEmpty("the event after the Clear is still written");
        before.Stored().ShouldNotContain(r => r.IsSessionTotal);

        // A session that started at the Clear keeps its total.
        var after = new CopilotRig();
        await after.Fx.GiveHistoryAsync();
        await ClearAsync(after.Fx, Watermark);
        after.Write(Start(T(30)), User(T(40)), Shutdown(T(50)));
        await after.Pass.RunAsync(CancellationToken.None);
        after.Stored().ShouldContain(r => r.IsSessionTotal);
    }

    [Fact]
    public async Task Writer_AfterClear_SessionStartedBefore_NoPaddedSubagentCount()
    {
        // The subagent file has no Agent or Task call in the main transcript, so it is counted by number on the main transcript's first day.
        var before = new WriterScenario();
        await before.GiveHistoryAsync();
        await ClearAsync(before.Fx, Watermark);
        before.Main(Settled, Usr(T(0)), Asst(T(40), "m1"));
        before.Sub("1", Settled, Asst(T(41), "m2"));
        await before.PassOnlyAsync();
        before.Stored().Sum(r => r.SubagentInvocations ?? 0).ShouldBe(0, "the session started before the Clear, so the number is dropped");
        before.StoredTurns().ShouldBe(2, "the messages after the Clear are written");

        var after = new WriterScenario();
        await after.GiveHistoryAsync();
        await ClearAsync(after.Fx, Watermark);
        after.Main(Settled, Usr(T(35)), Asst(T(40), "m1"));
        after.Sub("1", Settled, Asst(T(41), "m2"));
        await after.PassOnlyAsync();
        after.Stored().Sum(r => r.SubagentInvocations ?? 0).ShouldBe(1, "the session started after the Clear, so the number is kept");
    }

    [Fact]
    public async Task Writer_AfterClear_MessageStraddlingWatermark_ExcludedByEarliestRow()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        await ClearAsync(s.Fx, Watermark);

        // m1 is written in two revisions, one before the Clear and the larger one after it. Its earliest row is before the Clear, so the
        // whole message is dropped; keeping the later revision alone would count tokens of a message the Clear removed.
        s.Main(Settled, Usr(T(35)), Asst(T(29), "m1", output: 10), Asst(T(31), "m1", output: 99), Asst(T(40), "m2", output: 7));
        await s.PassOnlyAsync();

        s.StoredTurns().ShouldBe(1);
        s.Stored().Sum(r => r.OutputTokens ?? 0).ShouldBe(7);
    }

    [Fact]
    public async Task Writer_ClearDuringPass_BatchRefusedThenReparsed()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();

        // The transcript has a message before and one after the Clear that lands in the middle of the first pass.
        s.Main(Settled, Usr(T(0, hour: 12)), Asst(T(1, hour: 12), "m1"), Asst(D(21, 13, 0, 12), "m2"));
        var clearedAt = PassHarness.Start.AddSeconds(1);
        s.Store.OnReadClearedAt = () =>
        {
            s.Store.OnReadClearedAt = null;
            ClearAsync(s.Fx, clearedAt).GetAwaiter().GetResult();
        };

        await s.PassOnlyAsync();

        // The batch was built before the Clear, so the store refuses it and nothing is written.
        s.Store.Results[^1].Result.ShouldBe(SnapshotStoreResult.BatchBuiltBeforeClear);
        s.Stored().ShouldBeEmpty();
        s.ParseCount.ShouldBe(1);

        // The next pass reads the new watermark and parses again: only the message after the Clear is written.
        s.Clock.Advance(TimeSpan.FromMinutes(1));
        await s.PassOnlyAsync();
        s.ParseCount.ShouldBe(2);
        s.Store.Results[^1].Result.ShouldBe(SnapshotStoreResult.Written);
        s.StoredTurns().ShouldBe(1);
    }

    /// <summary>
    /// Pins today's rule for a subagent transcript that no <c>Agent</c> or <c>Task</c> call matches: after a Clear its number is kept
    /// when the main transcript starts at or after the watermark, whatever the subagent file records. That rests on the assumption of
    /// ADR-0008 (amendment of #580, "After a Clear", still marked <c>TODO: confirm</c>) that subagent transcripts are written only after
    /// the main transcript starts. Here the subagent file is older than the main transcript and the number is kept anyway; if the rule
    /// ever changes, this test changes visibly with it.
    /// </summary>
    [Fact]
    public async Task Writer_AfterClear_UnmatchedSubagentOlderThanMainStart_KeptUnderOrderingAssumption()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        await ClearAsync(s.Fx, Watermark);

        s.Main(Settled, Usr(T(40)), Asst(T(41), "m1"));
        s.Sub("1", Settled, Asst(T(10), "m2"));
        await s.PassOnlyAsync();

        s.Stored().Sum(r => r.SubagentInvocations ?? 0).ShouldBe(1, "kept: the main transcript starts after the Clear");
        s.StoredTurns().ShouldBe(1, "the old message of the subagent file is dropped by its own time");
    }

    private static readonly CancellationToken Ct = CancellationToken.None;

    private static DateTimeOffset At(int day, int hour, int minute) => new(2026, 12, day, hour, minute, 0, TimeSpan.Zero);

    /// <summary>A Claude session is passed once at <paramref name="beforeClear"/> with the given lines, so that rows exist before the Clear.</summary>
    private static async Task<WriterScenario> StoredBeforeClearAsync(DateTimeOffset beforeClear, params string[] lines)
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        s.Clock.Set(beforeClear);
        s.Main(Settled, lines);
        await s.PassOnlyAsync();
        s.Stored().ShouldNotBeEmpty("rows exist before the Clear");
        return s;
    }

    /// <summary>The user's Clear through <see cref="IUsageHistoryClear"/> at the watermark; afterwards nothing is stored and the clock is an hour later.</summary>
    private static async Task ClearThroughFlowAsync(WriterScenario s)
    {
        (await s.Fx.NewClear(new UsageHistoryClearFlowTests.FixedClock(Watermark)).ClearAsync(Ct)).ShouldBe(ClearResult.Done);
        s.Stored().ShouldBeEmpty("the Clear deleted the rows");
        s.Clock.Set(Watermark.AddHours(1));
    }

    [Fact]
    public async Task Clear_ThenReindex_OlderContributionsNotRewritten()
    {
        // Before the Clear: two messages of the day before (their own slice) and one of the Clear's day.
        var s = await StoredBeforeClearAsync(
            Watermark.AddMinutes(-5), Usr(D(19, 8, 0, 12)), Asst(D(19, 8, 5, 12), "old1"), Asst(D(19, 9, 0, 12), "old2"), Usr(T(0)), Asst(T(10), "m0"));
        s.Stored().Select(r => r.Day).Distinct().Order().ShouldBe([new DateOnly(2026, 12, 19), new DateOnly(2026, 12, 20)]);
        s.StoredTurns().ShouldBe(3);
        await ClearThroughFlowAsync(s);

        // The CLI still holds every old message; the transcript grows by one message after the Clear (the control).
        s.Main(Settled, Usr(D(19, 8, 0, 12)), Asst(D(19, 8, 5, 12), "old1"), Asst(D(19, 9, 0, 12), "old2"), Usr(T(0)), Asst(T(10), "m0"), Usr(T(35)), Asst(T(40), "m1"));
        await s.PassOnlyAsync();

        s.Stored().ShouldAllBe(r => r.Day == new DateOnly(2026, 12, 20), "no contribution of the day before the Clear comes back");
        s.StoredTurns().ShouldBe(1, "only the message after the Clear is written");
    }

    [Fact]
    public async Task Clear_SliceStraddlingClear_OnlyPostClearEvents()
    {
        var s = await StoredBeforeClearAsync(Watermark.AddMinutes(-5), Usr(T(0)), Asst(T(10), "m0", output: 10));
        s.Stored().Sum(r => r.OutputTokens ?? 0).ShouldBe(10);
        await ClearThroughFlowAsync(s);

        // The same day and model as the cleared slice: it holds events from both sides of the Clear.
        s.Main(Settled, Usr(T(0)), Asst(T(10), "m0", output: 10), Usr(T(35)), Asst(T(40), "m1", output: 7));
        await s.PassOnlyAsync();

        s.StoredTurns().ShouldBe(1);
        s.Stored().Sum(r => r.OutputTokens ?? 0).ShouldBe(7, "the tokens of the message before the Clear are not counted again");
        s.Stored().ShouldContain(r => r.Model == null, "the user turn after the Clear has its row");
    }

    [Fact]
    public async Task Clear_SliceStraddlingClear_UnitsKeptOnlyWithEveryRowTimedAfterWatermark()
    {
        var s = await StoredBeforeClearAsync(Watermark.AddMinutes(-5), Usr(T(0)), Asst(T(10), "m0"));
        await ClearThroughFlowAsync(s);

        // m1 has a row after the Clear and a row that records no time: the unit is dropped (the owner's decision: a small undercount).
        // m2 has every row timed after the Clear and is the control.
        string[] lines = [Usr(T(0)), Asst(T(10), "m0"), Usr(T(35)), Asst(T(40), "m1", output: 7), Asst(null, "m1", output: 9), Asst(T(41), "m2", output: 5)];
        s.Main(Settled, lines);
        await s.PassOnlyAsync();

        s.StoredTurns().ShouldBe(1);
        s.Stored().Sum(r => r.OutputTokens ?? 0).ShouldBe(5);

        // Without a Clear the same transcript counts m1 (with its untimed row) as well, so the drop above is the Clear's doing.
        var plain = new WriterScenario();
        await plain.GiveHistoryAsync();
        plain.Clock.Set(Watermark.AddHours(1));
        plain.Main(Settled, lines);
        await plain.PassOnlyAsync();
        plain.StoredTurns().ShouldBe(3);
    }

    [Fact]
    public async Task Clear_CopilotSessionStraddlingClear_SessionTotalNotWritten()
    {
        var c = new CopilotRig();
        await c.Fx.GiveHistoryAsync();
        c.Clock.Set(Watermark.AddMinutes(-5));
        c.Write(Start(T(0)), Tool(T(10)));
        await c.Pass.RunAsync(Ct);
        c.Stored().Sum(r => r.ToolCalls ?? 0).ShouldBe(1);

        (await c.Fx.NewClear(new UsageHistoryClearFlowTests.FixedClock(Watermark)).ClearAsync(Ct)).ShouldBe(ClearResult.Done);
        c.Stored().ShouldBeEmpty();
        c.Clock.Set(Watermark.AddHours(1));
        c.Write(Start(T(0)), Tool(T(10)), Tool(T(40)), Shutdown(T(50)));
        await c.Pass.RunAsync(Ct);

        c.Stored().Sum(r => r.ToolCalls ?? 0).ShouldBe(1, "the event after the Clear is the control: written");
        c.Stored().ShouldNotContain(r => r.IsSessionTotal, "the total of a session that started before the Clear includes what was cleared");
    }

    [Fact]
    public async Task Clear_SessionStraddlingClear_PaddedSubagentCountNotWritten()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        s.Clock.Set(Watermark.AddMinutes(-5));
        s.Main(Settled, Usr(T(0)), Asst(T(10), "m1"));
        s.Sub("1", Settled, Asst(T(11), "m2"));
        await s.PassOnlyAsync();
        s.Stored().Sum(r => r.SubagentInvocations ?? 0).ShouldBe(1, "before the Clear the number is written");
        await ClearThroughFlowAsync(s);

        s.Main(Settled, Usr(T(0)), Asst(T(10), "m1"), Usr(T(35)), Asst(T(40), "m3"));
        s.Sub("1", Settled, Asst(T(11), "m2"), Asst(T(41), "m4"));
        await s.PassOnlyAsync();

        s.Stored().Sum(r => r.SubagentInvocations ?? 0).ShouldBe(0, "the session started before the Clear, so its number includes cleared work");
        s.StoredTurns().ShouldBe(2, "the messages after the Clear are the control: written");
    }

    [Fact]
    public async Task Clear_SessionStartedAfterClear_PaddedSubagentCountWritten()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        await UsageHistoryClearFlowTests.StoreRowAsync(s.Fx);
        s.Fx.Rows.Stored("2026-12").ShouldNotBeEmpty("a row of another session exists before the Clear");
        await ClearThroughFlowAsync(s);

        s.Main(Settled, Usr(T(35)), Asst(T(40), "m1"));
        s.Sub("1", Settled, Asst(T(41), "m2"));
        await s.PassOnlyAsync();

        s.Stored().Sum(r => r.SubagentInvocations ?? 0).ShouldBe(1, "the session started after the Clear, so the number is kept");
        s.StoredTurns().ShouldBe(2);
    }

    [Fact]
    public async Task Clear_ThenNamesGranted_PreClearNamesNotWritten()
    {
        var s = await StoredBeforeClearAsync(
            Watermark.AddMinutes(-5), Usr(T(0)), Asst(T(10), "m0", tools: Tools(SkillUse("t1", "before-the-clear"))));
        s.Fx.Fs.Directory.Exists(s.Fx.Rows.NamesFolder).ShouldBeFalse("names were not given before the Clear");
        await ClearThroughFlowAsync(s);
        (await s.Fx.Service.GiveAsync(ConsentKinds.AgentNames, Ct)).ShouldBeDone();

        s.Main(
            Settled, Usr(T(0)), Asst(T(10), "m0", tools: Tools(SkillUse("t1", "before-the-clear"))),
            Usr(T(35)), Asst(T(40), "m1", tools: Tools(SkillUse("t2", "after-the-clear"))));
        await s.PassOnlyAsync();

        var names = s.Fx.Rows.StoredNames("2026-12").Select(n => n.Name).ToList();
        names.ShouldBe(["after-the-clear"], "the name of the skill used after the Clear is the control; the one before it never comes back");
    }

    [Fact]
    public async Task Clear_ThenNewHistoryTextGiven_WatermarkKept()
    {
        var s = await StoredBeforeClearAsync(Watermark.AddMinutes(-5), Usr(T(0)), Asst(T(10), "m0"));
        await ClearThroughFlowAsync(s);
        var f = s.Fx;
        var saltBefore = f.Fs.File.ReadAllText(f.Rows.SaltPath);

        f.Versions[ConsentKinds.UsageHistory] = 2;
        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.NewTextPending);
        await f.GiveHistoryAsync();

        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.Given);
        UsageHistoryClearFlowTests.ClearedAtOfConsents(f).ShouldBe(Watermark, "a give of a new text never moves the watermark");
        UsageHistoryClearFlowTests.ClearedJson(f).ShouldBe(Watermark);
        f.Fs.File.ReadAllText(f.Rows.SaltPath).ShouldBe(saltBefore, "no new salt");

        s.Main(Settled, Usr(T(0)), Asst(T(10), "m0"), Usr(T(35)), Asst(T(40), "m1"));
        await s.PassOnlyAsync();

        s.StoredTurns().ShouldBe(1, "the message after the Clear is written, the one before it is not");
    }

    [Fact]
    public async Task Writer_ClearBetweenWatermarkReadAndUpsert_ViaFlow_BatchRefused()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        s.Clock.Set(At(20, 11, 0));
        s.Main(Settled, Usr(T(0)), Asst(T(10), "m1"));

        // The Clear is called while the pass parses, after the pass read the old watermark. While it waits for the store lock time passes:
        // the clock reads 11:10 when the lock is held and 10:30 when it is not, so a Clear that reads the clock before the lock would
        // stamp an instant before the batch's build time (11:00) and let the batch through.
        var clock = new WaitedForLockClock(() => s.Fx.Snapshots.ReadClearedAtAsync(Ct), whileHeld: At(20, 11, 10), otherwise: Watermark);
        s.Store.OnReadClearedAt = () =>
        {
            s.Store.OnReadClearedAt = null;
            s.Fx.NewClear(clock).ClearAsync(Ct).GetAwaiter().GetResult().ShouldBe(ClearResult.Done);
        };

        await s.PassOnlyAsync();
        await clock.Probe!;

        clock.StoreWasBlocked.ShouldBeTrue("the clock was read while the store lock was held");
        s.Store.Results[^1].Result.ShouldBe(SnapshotStoreResult.BatchBuiltBeforeClear);
        s.Stored().ShouldBeEmpty("the batch built before the Clear instant was refused");

        // The next pass reads the new watermark: only a message after it is written.
        s.Main(Settled, Usr(T(0)), Asst(T(10), "m1"), Usr(D(20, 11, 20, 12)), Asst(D(20, 11, 20, 12), "m2"));
        s.Clock.Set(At(20, 11, 30));
        await s.PassOnlyAsync();
        s.Store.Results[^1].Result.ShouldBe(SnapshotStoreResult.Written);
        s.StoredTurns().ShouldBe(1);
    }

    /// <summary>A clock for a Clear that has to wait for the store lock: it reads one time while the lock is held and another when it is free.</summary>
    private sealed class WaitedForLockClock(Func<Task> probe, DateTimeOffset whileHeld, DateTimeOffset otherwise) : TimeProvider
    {
        public bool StoreWasBlocked { get; private set; }

        public Task? Probe { get; private set; }

        public override DateTimeOffset GetUtcNow()
        {
            Probe = Task.Run(probe);
            StoreWasBlocked = !Probe.Wait(TimeSpan.FromMilliseconds(200));
            return StoreWasBlocked ? whileHeld : otherwise;
        }
    }

    private static string Start(string at) => Json("session.start", at, """{"copilotVersion":"1.0.117"}""");

    private static string User(string at) => Json("user.message", at, """{"content":"hello"}""");

    /// <summary>One finished tool call: an event with a stored counter.</summary>
    private static string Tool(string at) =>
        Json("tool.execution_complete", at, """{"toolCallId":"c","success":true}""");

    private static string Shutdown(string at) =>
        Json("session.shutdown", at, """{"totalPremiumRequests":1,"totalNanoAiu":2,"modelMetrics":{"m1":{"requests":{"count":1},"usage":{"inputTokens":1}}}}""");

    /// <summary>One Copilot session on a mock file system with the real reader, the real consent layer and store, and the pass.</summary>
    private sealed class CopilotRig
    {
        private readonly string id = NewId();

        public CopilotRig()
        {
            var index = Substitute.For<ISessionIndex>();
            index.GetAllAsync(Arg.Any<CancellationToken>()).Returns(_ =>
                new ValueTask<IReadOnlyList<Session>>([new Session { Id = id, Source = SessionSource.Copilot, Cwd = "C:/work/app", StartedAt = PassHarness.Start.AddDays(-1) }]));
            var startup = new ConsentStartupState();
            startup.MarkFinished();
            var reader = new CopilotSessionReader(Fx.Fs, Options(), NullLogger<CopilotSessionReader>.Instance, new SwitchableZone(), new ContributionIdBuilder());
            Pass = new UsageHistoryPass(
                startup, Fx.Gate, new RecordingStore(Fx.Snapshots), Fx.Store, index, new FakeExcludedList(), [reader], Fx.Fs, new HeldSessionTracker(), Clock, new ListLogger<UsageHistoryPass>());
        }

        public ConsentFixture Fx { get; } = new();

        public SettableClock Clock { get; } = new(PassHarness.Start);

        public UsageHistoryPass Pass { get; }

        public void Write(params string[] lines)
        {
            var path = $@"{CopilotRoot}\{id}\events.jsonl";
            WriteLines(Fx.Rows.Mock!, path, lines);
            Fx.Rows.Mock!.File.SetLastWriteTimeUtc(path, Clock.GetUtcNow().AddMinutes(-30).UtcDateTime);
        }

        public List<ContributionRecord> Stored() => [.. Fx.Rows.Stored("2026-12")];
    }
}
