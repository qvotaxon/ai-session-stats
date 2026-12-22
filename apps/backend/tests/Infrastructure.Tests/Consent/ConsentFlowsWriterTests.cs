using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Tests.Snapshots;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.ClaudeTranscriptRows;
using static SessionInsights.Infrastructure.Tests.Consent.ConsentFixture;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>
/// The consent flows of #549 pinned at writer level (#552, ADR-0008 amendments of #544 and #580, ADR-0021): back-fill and withdrawal,
/// a grant after a withdrawal and after a lost record, the order of a withdrawal, and decline and withdrawal in every state. The real
/// consent layer, store, reader and writer pass run on a mock file system. Each test holds a control that is written, so none can pass
/// by writing or deleting nothing.
/// </summary>
public sealed class ConsentFlowsWriterTests
{
    private static readonly TimeSpan Settled = TimeSpan.FromMinutes(30);
    private static readonly CancellationToken Ct = CancellationToken.None;

    /// <summary>The Clear: 20 December, 10:30 UTC.</summary>
    private static readonly DateTimeOffset Watermark = new(2026, 12, 20, 10, 30, 0, TimeSpan.Zero);

    private static string T(int minute, int hour = 10) => D(20, hour, minute, 12);

    /// <summary>One message before the Clear and one after it.</summary>
    private static string[] TwoSidedSession() => [Usr(T(0)), Asst(T(10), "m0"), Usr(T(35)), Asst(T(40), "m1")];

    private static string[] SkillSession(string skill = "skill-a") =>
        [Usr(T(0)), Asst(T(10), "m0", tools: Tools(SkillUse("t1", skill)))];

    private static async Task<WriterScenario> BackfillAsync()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        s.Main(Settled, SkillSession());
        s.Fx.WriteRoot("notes.txt", "not the store's");
        return s;
    }

    private static string[] Names(WriterScenario s) => [.. s.Fx.Rows.StoredNames("2026-12").Select(n => n.Name).Order()];

    private static string SaltOf(ConsentFixture f) => f.Fs.File.ReadAllText(f.Rows.SaltPath);

    /// <summary>Every file of the snapshots folder with its bytes.</summary>
    private static Dictionary<string, string> FolderBytes(ConsentFixture f) =>
        f.Rows.FilesUnderFolder().ToDictionary(n => n, n => Convert.ToBase64String(f.Fs.File.ReadAllBytes(f.Fs.Path.Combine(f.Folder, n))));

    [Fact]
    public async Task Writer_ConsentWithdrawnDuringBackfill_NothingRemains()
    {
        // The control: the same back-fill without a withdrawal writes rows.
        var control = await BackfillAsync();
        await control.PassOnlyAsync();
        control.Stored().ShouldNotBeEmpty();

        // Order 1: the withdrawal lands after the parse and before the upsert.
        var before = await BackfillAsync();
        before.Store.UpsertOverride = () =>
        {
            before.Fx.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct).GetAwaiter().GetResult().ShouldBeDone();
            return null;
        };
        await before.PassOnlyAsync();
        before.Store.Upserts.Count.ShouldBe(1, "the batch was built and offered to the store");
        before.Fx.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.Withdrawn);
        before.Fx.AllFiles().ShouldBe(["consents.json", "notes.txt"]);

        // Order 2: the withdrawal is queued behind the upsert's lock, so the rows are written first and then deleted.
        var behind = await BackfillAsync();
        Task<ConsentChangeResult>? withdrawal = null;
        behind.Fx.Rows.Hooked!.BeforeMove = (_, destination) =>
        {
            if (withdrawal is null && destination == behind.Fx.Rows.MonthPath("2026-12"))
            {
                withdrawal = Task.Run(() => behind.Fx.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct));
            }
        };
        await behind.PassOnlyAsync();
        var pending = withdrawal.ShouldNotBeNull("the upsert reached the month file");
        (await pending).ShouldBeDone();
        behind.Store.Results.Single().Result.ShouldBe(SnapshotStoreResult.Written, "the rows were written before the withdrawal ran");
        behind.Fx.AllFiles().ShouldBe(["consents.json", "notes.txt"]);
    }

    [Fact]
    public async Task Regrant_AfterWithdrawal_NoWatermarkBackfillsPresent()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        var f = s.Fx;
        s.Main(Settled, TwoSidedSession());
        await s.PassOnlyAsync();
        s.StoredTurns().ShouldBe(2);
        var firstSalt = SaltOf(f);

        (await f.NewClear(new UsageHistoryClearFlowTests.FixedClock(Watermark)).ClearAsync(Ct)).ShouldBe(ClearResult.Done);
        await s.PassOnlyAsync();
        s.StoredTurns().ShouldBe(1, "control: while the Clear holds, only the message after it is written");
        UsageHistoryClearFlowTests.ClearedAtOfConsents(f).ShouldBe(Watermark);
        f.Fs.File.Exists(UsageHistoryClearFlowTests.ClearedJsonPath(f)).ShouldBeTrue();

        (await f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct)).ShouldBeDone();
        await f.GiveHistoryAsync();

        SaltOf(f).ShouldNotBe(firstSalt, "a new salt");
        UsageHistoryClearFlowTests.ClearedAtOfConsents(f).ShouldBeNull("the withdrawal removed clearedAt");
        f.Fs.File.Exists(UsageHistoryClearFlowTests.ClearedJsonPath(f)).ShouldBeFalse();
        s.Stored().ShouldBeEmpty();
        await s.PassOnlyAsync();

        s.StoredTurns().ShouldBe(2, "everything still on disk is back-filled, also what came before the old Clear");
    }

    [Fact]
    public async Task Grant_AfterLostRecord_WatermarkKept()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        var f = s.Fx;
        s.Main(Settled, TwoSidedSession());
        await s.PassOnlyAsync();
        s.StoredTurns().ShouldBe(2);
        (await f.NewClear(new UsageHistoryClearFlowTests.FixedClock(Watermark)).ClearAsync(Ct)).ShouldBe(ClearResult.Done);
        await s.PassOnlyAsync();
        s.StoredTurns().ShouldBe(1, "control: the message after the Clear is written");
        var salt = SaltOf(f);

        f.Fs.File.Delete(f.ConsentsPath);
        await f.GiveHistoryAsync();
        s.Restart();

        SaltOf(f).ShouldBe(salt, "no new salt");
        UsageHistoryClearFlowTests.ClearedJson(f).ShouldBe(Watermark);
        s.Main(Settled, [.. TwoSidedSession(), Usr(T(50)), Asst(T(55), "m2")]);
        await s.PassOnlyAsync();

        s.StoredTurns().ShouldBe(2, "the messages after the Clear are written (the control); the one before it does not come back");
    }

    [Fact]
    public async Task Withdraw_FollowsConsentOrder_FolderLockMarkerAndAsideFilesRemoved()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        await f.UpsertAsync(await f.SliceAsync());
        (await f.NewClear(new UsageHistoryClearFlowTests.FixedClock(Watermark)).ClearAsync(Ct)).ShouldBe(ClearResult.Done);
        UsageHistoryClearFlowTests.ClearedAtOfConsents(f).ShouldBe(Watermark);

        f.WriteFolder("2026-12.jsonl", "row");
        f.WriteFolder("names/2026-12.jsonl", "name");
        await f.Snapshots.RunExclusiveAsync(steps => steps.WriteClearMarker(Watermark), Ct);
        f.WriteRoot("snapshots.clear-pending.tmp", "{}");
        f.WriteRoot("consents.unreadable-20261201T100000Z.json", "x");
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeTrue();
        f.Fs.Directory.Exists(f.Rows.NamesFolder).ShouldBeTrue();

        // The first delete of a file or of a folder (the recursive delete of snapshots/ is a directory delete) sees the record.
        string? atFirstDelete = null;
        f.Rows.Hooked!.BeforeDelete = _ => atFirstDelete ??= f.ReadConsents();
        f.Rows.HookedDir!.BeforeDirectoryDelete = _ => atFirstDelete ??= f.ReadConsents();

        (await f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct)).ShouldBeDone();

        atFirstDelete.ShouldNotBeNull();
        atFirstDelete.ShouldContain("withdraw", Case.Sensitive, "the answer is durable before the first delete");
        atFirstDelete.ShouldNotContain("clearedAt", Case.Sensitive, "clearedAt is removed in the same write");
        f.Fs.Directory.Exists(f.Folder).ShouldBeFalse();
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeFalse();
        f.Fs.File.Exists(f.Rows.MarkerPath + ".tmp").ShouldBeFalse();
        f.Fs.File.Exists(f.Rows.LockPath).ShouldBeFalse();
        f.AsideFiles().ShouldBeEmpty();
        f.AllFiles().ShouldBe(["consents.json"]);
    }

    /// <summary>A stored row (and so a month file and an index), then the state under test.</summary>
    private static async Task ArrangeAsync(ConsentFixture f, string state)
    {
        await f.GiveHistoryAsync();
        await f.UpsertAsync(await f.SliceAsync());
        f.Fs.File.Exists(f.Rows.MonthPath("2026-12")).ShouldBeTrue("a row is stored before the state is made");
        switch (state)
        {
            case "new-text-pending":
                f.Versions[ConsentKinds.UsageHistory] = 2;
                f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.NewTextPending);
                break;
            case "new-text-declined":
                f.Versions[ConsentKinds.UsageHistory] = 2;
                (await f.Service.DeclineAsync(ConsentKinds.UsageHistory, Ct)).ShouldBeDone();
                f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.NewTextDeclined);
                break;
            case "declined":
                f.Seed(Kind(ConsentKinds.UsageHistory, Answer("decline", 1, 1)));
                f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.Declined);
                break;
            case "salt-missing":
                f.Fs.File.Delete(f.Rows.SaltPath);
                break;
            case "journal-unreadable":
                f.WriteFolder("write-pending.json", "not json");
                break;
            case "record-missing":
                f.Fs.File.Delete(f.ConsentsPath);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(state), state, null);
        }
    }

    [Theory]
    [InlineData("new-text-pending")]
    [InlineData("new-text-declined")]
    [InlineData("declined")]
    [InlineData("salt-missing")]
    [InlineData("journal-unreadable")]
    public async Task Consent_DeclineInPausedState_DeletesNothing(string state)
    {
        var f = new ConsentFixture();
        await ArrangeAsync(f, state);
        var before = FolderBytes(f);
        before.Keys.ShouldContain("2026-12.jsonl");
        var consentsBefore = f.ReadConsents();

        (await f.Service.DeclineAsync(ConsentKinds.UsageHistory, Ct)).ShouldBeDone();

        FolderBytes(f).ShouldBe(before);
        f.ReadConsents().ShouldNotBe(consentsBefore, "control: the decline itself is recorded");
    }

    [Theory]
    [InlineData("new-text-pending")]
    [InlineData("new-text-declined")]
    [InlineData("declined")]
    [InlineData("salt-missing")]
    [InlineData("journal-unreadable")]
    [InlineData("record-missing")]
    public async Task Consent_WithdrawInPausedState_DeletesEverything(string state)
    {
        var f = new ConsentFixture();
        await ArrangeAsync(f, state);
        f.Fs.File.Exists(f.Rows.MonthPath("2026-12")).ShouldBeTrue();
        f.WriteRoot("consents.unreadable-20261201T100000Z.json", "x");

        (await f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct)).ShouldBeDone();

        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.Withdrawn);
        f.AllFiles().ShouldBe(["consents.json"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Consent_DeclineAfterLostRecord_DeletesNothing(bool unreadable)
    {
        var f = new ConsentFixture();
        await ArrangeAsync(f, "record-missing");
        if (unreadable)
        {
            f.WriteRoot("consents.json", "{ not json");
        }

        var before = FolderBytes(f);
        before.Keys.ShouldContain("2026-12.jsonl");

        (await f.Service.DeclineAsync(ConsentKinds.UsageHistory, Ct)).ShouldBeDone();

        FolderBytes(f).ShouldBe(before);
        f.ReadConsents().ShouldContain("decline", Case.Sensitive, "control: the decline is recorded in a new record");
    }

    [Fact]
    public async Task Reask_AfterLostRecord_NamesDeclineKeepsNames()
    {
        var s = new WriterScenario();
        await s.Fx.GiveBothAsync();
        s.Main(Settled, SkillSession());
        await s.PassOnlyAsync();
        Names(s).ShouldBe(["skill-a"]);
        var metrics = s.Stored();
        metrics.ShouldNotBeEmpty();

        s.Fx.Fs.File.Delete(s.Fx.ConsentsPath);
        await s.GiveHistoryAsync();
        (await s.Fx.Service.DeclineAsync(ConsentKinds.AgentNames, Ct)).ShouldBeDone();

        s.Fx.Service.StateOf(ConsentKinds.AgentNames).ShouldBe(ConsentState.Declined);
        Names(s).ShouldBe(["skill-a"], "a decline never deletes the names held");
        s.Fx.Fs.Directory.Exists(s.Fx.Rows.NamesFolder).ShouldBeTrue();
        await s.PassOnlyAsync();
        Names(s).ShouldBe(["skill-a"], "a pass does not delete them either");

        // The names stay until agent-names is withdrawn; the figures stay with them.
        (await s.Fx.Service.WithdrawAsync(ConsentKinds.AgentNames, Ct)).ShouldBeDone();
        s.Fx.Fs.Directory.Exists(s.Fx.Rows.NamesFolder).ShouldBeFalse();
        s.Stored().ShouldBe(metrics);
    }
}
