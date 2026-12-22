using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Tests.Consent;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.ClaudeTranscriptRows;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>
/// The names consent end to end (#552, ADR-0008, amendments of #544 and #580): the writer's memory belongs to one epoch, and the
/// moment <c>agent-names</c> is given is part of it, so that sessions parsed with names off are parsed again when names are given
/// (the back-fill), also after a withdrawal and a new give between two passes. The real reader, consent layer and store run.
/// </summary>
public sealed class UsageHistoryNamesTests
{
    private static readonly TimeSpan Settled = TimeSpan.FromMinutes(30);
    private static readonly CancellationToken Ct = CancellationToken.None;

    private static string T(int minute, int hour = 10) => D(20, hour, minute, 12);

    private static string[] SkillSession(string skill = "skill-a") =>
        [Usr(T(0)), Asst(T(10), "m0", tools: Tools(SkillUse("t1", skill)))];

    private static string[] Names(WriterScenario s) => [.. s.Fx.Rows.StoredNames("2026-12").Select(n => n.Name).Order()];

    [Fact]
    public async Task Writer_NamesConsentGrantedLater_NamesBackfilledFromPresentTranscripts()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        s.Main(Settled, SkillSession());
        await s.PassOnlyAsync();
        s.Stored().ShouldNotBeEmpty("the metrics are written with names off");
        s.Fx.Fs.Directory.Exists(s.Fx.Rows.NamesFolder).ShouldBeFalse();
        var parsesBefore = s.ParseCount;

        (await s.Fx.Service.GiveAsync(ConsentKinds.AgentNames, Ct)).ShouldBeDone();
        await s.PassOnlyAsync();

        s.ParseCount.ShouldBe(parsesBefore + 1, "the unchanged session is parsed again, with names");
        Names(s).ShouldBe(["skill-a"]);
    }

    [Fact]
    public async Task Writer_NamesGrantedLater_HeldSessionGetsNoNames()
    {
        // A session held for good (a file of it is gone from the read) gets nothing written, so no name row either; the control is a
        // session that is not held, whose name is written in the same pass.
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        s.Main(Settled, Usr(T(0)), Asst(T(1), "m0"));
        s.Sub("1", Settled, Asst(T(2), "m1", tools: Tools(SkillUse("t1", "in-the-pruned-file"))));
        await s.PassOnlyAsync();
        s.Prune(s.SubPath("1"));
        await s.PassOnlyAsync();
        s.LastHold.ShouldBe(HoldReason.FileMissing);

        (await s.Fx.Service.GiveAsync(ConsentKinds.AgentNames, Ct)).ShouldBeDone();
        s.Main(Settled, Usr(T(0)), Asst(T(1), "m0", tools: Tools(SkillUse("t2", "in-the-main-file"))));
        await s.PassOnlyAsync();
        s.LastHold.ShouldBe(HoldReason.FileMissing);
        s.Fx.Rows.StoredNames("2026-12").ShouldBeEmpty("the held session got no names");

        // Control: a second session that may be written gets its name in a pass with the same epoch (the names are given).
        var control = new WriterScenario();
        await control.Fx.GiveBothAsync();
        control.Main(Settled, SkillSession("control-name"));
        await control.PassOnlyAsync();
        Names(control).ShouldBe(["control-name"]);
    }

    [Fact]
    public async Task Writer_NamesConsentOff_NoNameFile()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        s.Main(Settled, SkillSession());
        await s.PassOnlyAsync();

        s.Stored().ShouldNotBeEmpty("control: the metrics are written");
        s.Fx.Fs.Directory.Exists(s.Fx.Rows.NamesFolder).ShouldBeFalse();
        s.Fx.Rows.FilesUnderFolder().ShouldNotContain(f => f.Contains("names", StringComparison.OrdinalIgnoreCase));
        var journal = s.Fx.Fs.Path.Combine(s.Fx.Folder, "write-pending.json");
        if (s.Fx.Fs.File.Exists(journal))
        {
            s.Fx.Fs.File.ReadAllText(journal).ShouldNotContain("skill-a", Case.Insensitive);
        }

        s.Store.Upserts.ShouldAllBe(u => u.Names.Count == 0);
    }

    [Fact]
    public async Task Writer_NamesWithdrawn_NamesFolderGoneMetricsKept()
    {
        var s = new WriterScenario();
        await s.Fx.GiveBothAsync();
        s.Main(Settled, SkillSession());
        await s.PassOnlyAsync();
        Names(s).ShouldBe(["skill-a"]);
        s.Fx.Fs.Directory.Exists(s.Fx.Rows.NamesFolder).ShouldBeTrue();
        var metrics = s.Stored();
        metrics.ShouldNotBeEmpty();

        (await s.Fx.Service.WithdrawAsync(ConsentKinds.AgentNames, Ct)).ShouldBeDone();
        s.Fx.Fs.Directory.Exists(s.Fx.Rows.NamesFolder).ShouldBeFalse();
        s.Stored().ShouldBe(metrics, "the figures stay at once, before any later pass can write them again");
        await s.PassOnlyAsync();

        s.Fx.Fs.Directory.Exists(s.Fx.Rows.NamesFolder).ShouldBeFalse();
        s.Stored().ShouldBe(metrics, "the figures stay");
        s.Fx.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.Given);
    }

    [Fact]
    public async Task Writer_HistoryWithdrawn_NamesWithdrawnToo()
    {
        var s = new WriterScenario();
        await s.Fx.GiveBothAsync();
        s.Main(Settled, SkillSession());
        await s.PassOnlyAsync();
        s.Fx.Fs.Directory.Exists(s.Fx.Rows.NamesFolder).ShouldBeTrue();

        (await s.Fx.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct)).ShouldBeDone();

        s.Fx.Store.Load().Answers(ConsentKinds.AgentNames).Last().Action.ShouldBe(ConsentAction.Withdraw, "the withdrawal of the history withdraws the names too");
        s.Fx.Service.StateOf(ConsentKinds.AgentNames).ShouldNotBe(ConsentState.Given);
        s.Fx.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.Withdrawn);
        s.Fx.Fs.Directory.Exists(s.Fx.Folder).ShouldBeFalse();
        s.Fx.AllFiles().ShouldBe(["consents.json"]);
    }

    [Fact]
    public async Task HistoryRegrantedAfterWithdrawal_NamesNotWrittenUntilNamesGranted()
    {
        var s = new WriterScenario();
        await s.Fx.GiveBothAsync();
        s.Main(Settled, SkillSession());
        await s.PassOnlyAsync();
        Names(s).ShouldBe(["skill-a"]);
        (await s.Fx.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct)).ShouldBeDone();

        await s.GiveHistoryAsync();
        await s.PassOnlyAsync();

        s.Stored().ShouldNotBeEmpty("control: the back-fill writes the metrics");
        s.Fx.Fs.Directory.Exists(s.Fx.Rows.NamesFolder).ShouldBeFalse("the names consent did not come back with the history");
        s.Fx.Service.StateOf(ConsentKinds.AgentNames).ShouldNotBe(ConsentState.Given);

        (await s.Fx.Service.GiveAsync(ConsentKinds.AgentNames, Ct)).ShouldBeDone();
        await s.PassOnlyAsync();
        Names(s).ShouldBe(["skill-a"]);
    }

    [Fact]
    public async Task Writer_NamesWithdrawnAndGivenAgainBetweenPasses_NamesBackfilled()
    {
        var s = new WriterScenario();
        await s.Fx.GiveBothAsync();
        s.Main(Settled, SkillSession());
        await s.PassOnlyAsync();
        Names(s).ShouldBe(["skill-a"]);

        // No pass runs between the withdrawal and the new give: the writer sees names given before and after.
        (await s.Fx.Service.WithdrawAsync(ConsentKinds.AgentNames, Ct)).ShouldBeDone();
        s.Fx.Fs.Directory.Exists(s.Fx.Rows.NamesFolder).ShouldBeFalse();
        (await s.Fx.Service.GiveAsync(ConsentKinds.AgentNames, Ct)).ShouldBeDone();
        await s.PassOnlyAsync();

        Names(s).ShouldBe(["skill-a"], "the unchanged session is parsed again and its names are written again");
    }

    [Fact]
    public async Task Writer_NamesWithdrawnBetweenParseAndUpsert_NoNameWritten()
    {
        var s = new WriterScenario();
        await s.Fx.GiveBothAsync();
        s.Main(Settled, SkillSession());

        // The names are withdrawn after the parse (which read the names) and before the upsert: the store checks again inside its lock.
        s.Store.UpsertOverride = () =>
        {
            s.Fx.Service.WithdrawAsync(ConsentKinds.AgentNames, Ct).GetAwaiter().GetResult().ShouldBeDone();
            return null;
        };
        await s.PassOnlyAsync();

        s.Store.Upserts.Single().Names.ShouldNotBeEmpty("the parse had read a name, so the guard is the store's");
        s.Stored().ShouldNotBeEmpty("control: the metrics are written");
        s.Fx.Rows.StoredNames("2026-12").ShouldBeEmpty();
        s.Fx.Fs.Directory.Exists(s.Fx.Rows.NamesFolder).ShouldBeFalse();
    }

    [Fact]
    public async Task Writer_CountedSessionTurnsNamesKept_LeavesTheHeldCount()
    {
        // The latest store result of a session counts: a session held for good (a file is gone) is counted, and when its file is back and
        // the next result is "names kept" (a stale slice with names while names are off), it is not counted any more.
        var s = new WriterScenario();
        await s.Fx.GiveBothAsync();
        s.Main(Settled, Usr(T(0)), Asst(T(1), "m0"));
        s.Sub("1", Settled, Asst(T(2), "m1", tools: Tools(SkillUse("t1", "in-the-sub-file"))));
        await s.PassOnlyAsync();
        var namesBefore = Names(s);
        namesBefore.ShouldContain("in-the-sub-file");
        s.Prune(s.SubPath("1"));
        await s.PassOnlyAsync();
        s.LastHold.ShouldBe(HoldReason.FileMissing);
        s.Tracker.Count.ShouldBe(1);

        // The record is lost and history is given again: the rows and the names stay, names are not given.
        s.Fx.Fs.File.Delete(s.Fx.ConsentsPath);
        await s.GiveHistoryAsync();
        s.Fx.Service.StateOf(ConsentKinds.AgentNames).ShouldNotBe(ConsentState.Given);
        await s.PassOnlyAsync();
        s.Tracker.Count.ShouldBe(1, "the file is still gone");

        // The subagent file is back with its message on the next day: the old slice is stale and holds a name row.
        s.Sub("1", Settled, Asst(D(21, 10, 2, 12), "m1", tools: Tools(SkillUse("t1", "in-the-sub-file"))));
        await s.PassOnlyAsync();

        s.LastHold.ShouldBe(HoldReason.NamesKept);
        s.Tracker.Count.ShouldBe(0);
        Names(s).ShouldBe(namesBefore, "the names stay");
    }
}
