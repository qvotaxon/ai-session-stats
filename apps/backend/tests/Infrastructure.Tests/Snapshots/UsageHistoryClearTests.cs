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
            s.Stored().Sum(r => r.UserTurns ?? 0).ShouldBe(1);
        }
        else
        {
            var c = new CopilotRig();
            await c.Fx.GiveHistoryAsync();
            await ClearAsync(c.Fx, Watermark);

            c.Write(Start(T(0)), User(T(10)), User(T(30)), User(T(40)));
            await c.Pass.RunAsync(CancellationToken.None);

            c.Stored().Sum(r => r.UserTurns ?? 0).ShouldBe(2);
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

    private static string Start(string at) => Json("session.start", at, """{"copilotVersion":"1.0.117"}""");

    private static string User(string at) => Json("user.message", at, """{"content":"hello"}""");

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
                startup, Fx.Gate, new RecordingStore(Fx.Snapshots), Fx.Store, index, [reader], Fx.Fs, new HeldSessionTracker(), new SettableClock(PassHarness.Start), new ListLogger<UsageHistoryPass>());
        }

        public ConsentFixture Fx { get; } = new();

        public UsageHistoryPass Pass { get; }

        public void Write(params string[] lines)
        {
            var path = $@"{CopilotRoot}\{id}\events.jsonl";
            WriteLines(Fx.Rows.Mock!, path, lines);
            Fx.Rows.Mock!.File.SetLastWriteTimeUtc(path, PassHarness.Start.AddMinutes(-30).UtcDateTime);
        }

        public List<ContributionRecord> Stored() => [.. Fx.Rows.Stored("2026-12")];
    }
}
