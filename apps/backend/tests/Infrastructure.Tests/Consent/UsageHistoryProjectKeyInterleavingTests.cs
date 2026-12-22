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
using static SessionInsights.Infrastructure.Tests.Consent.UsageHistoryClearFlowTests;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>
/// The user's action "start a new project key" (#641) against a Clear, a withdrawal, a pass and a pending-Clear marker that run at the
/// same moment, and the rule that nothing else creates a salt. The real consent layer, store, reader and writer pass run on a mock file
/// system. Every hook asserts that it fired, and every assertion about the action's own effect comes right after it.
/// </summary>
public sealed class UsageHistoryProjectKeyInterleavingTests
{
    private static readonly TimeSpan Settled = TimeSpan.FromMinutes(30);
    private static readonly CancellationToken Ct = CancellationToken.None;

    /// <summary>The Clear: 20 December, 10:30 UTC.</summary>
    private static readonly DateTimeOffset Watermark = new(2026, 12, 20, 10, 30, 0, TimeSpan.Zero);

    private static string T(int minute, int hour = 10) => D(20, hour, minute, 12);

    /// <summary>One message before the Clear and one after it.</summary>
    private static string[] TwoSidedSession() => [Usr(T(0)), Asst(T(10), "m0"), Usr(T(35)), Asst(T(40), "m1")];

    private static async Task<string> SaltIdAsync(ConsentFixture f) => (await f.Snapshots.GetProjectHasherAsync(Ct))!.SaltId;

    /// <summary>Every file of the snapshots folder with its bytes.</summary>
    private static Dictionary<string, string> FolderBytes(ConsentFixture f) =>
        f.Rows.FilesUnderFolder().ToDictionary(n => n, n => Convert.ToBase64String(f.Fs.File.ReadAllBytes(f.Fs.Path.Combine(f.Folder, n))));

    /// <summary>
    /// A given history in which a pass wrote both units, and a file of the user's own next to the store's. With <paramref name="removeFolder"/>
    /// the folder is then removed by hand: no salt, no folder, no cleared.json, and no clearedAt in the record.
    /// </summary>
    private static async Task<WriterScenario> GivenAsync(bool removeFolder)
    {
        var s = new WriterScenario();
        var f = s.Fx;
        await s.GiveHistoryAsync();
        s.Main(Settled, TwoSidedSession());
        await s.PassOnlyAsync();
        s.StoredTurns().ShouldBe(2, "control: before anything happens both units are written");
        f.WriteRoot("notes.txt", "not the store's");
        if (removeFolder)
        {
            f.Fs.Directory.Delete(f.Folder, recursive: true);
            f.Fs.Directory.Exists(f.Folder).ShouldBeFalse("precondition: the folder is gone");
        }

        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.Given);
        ClearedAtOfConsents(f).ShouldBeNull("precondition: no Clear time anywhere");
        return s;
    }

    private static async Task ControlActionCreatesAsync()
    {
        var control = await GivenAsync(removeFolder: true);
        (await control.Fx.NewProjectKey().StartNewProjectKeyAsync(Ct)).ShouldBe(NewProjectKeyResult.Created, "control: the action alone creates the salt");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NewProjectKey_ClearInFlight_BothOrders_WatermarkHolds(bool actionBehindClear)
    {
        var s = await GivenAsync(removeFolder: true);
        var f = s.Fx;
        var clear = f.NewClear(new FixedClock(Watermark));
        var fired = false;
        Task<NewProjectKeyResult>? action = null;
        Task<ClearResult>? queuedClear = null;
        ClearResult clearResult;
        NewProjectKeyResult actionResult;

        if (actionBehindClear)
        {
            // With no folder the Clear writes only the marker and the record's clearedAt. The action is called directly inside the hold,
            // at the marker's move, and runs when the Clear has finished.
            f.Rows.Hooked!.BeforeMove = (_, destination) =>
            {
                if (!fired && destination == f.Rows.MarkerPath)
                {
                    fired = true;
                    action = f.NewProjectKey().StartNewProjectKeyAsync(Ct);
                }
            };
            clearResult = await clear.ClearAsync(Ct);
            fired.ShouldBeTrue("the Clear reached the marker");
            actionResult = await action.ShouldNotBeNull();
        }
        else
        {
            // The Clear is queued from inside the action's hold, at its salt move, and runs when the action has finished.
            f.Rows.Hooked!.BeforeMove = (_, destination) =>
            {
                if (!fired && destination == f.Rows.SaltPath)
                {
                    fired = true;
                    queuedClear = Task.Run(() => clear.ClearAsync(Ct));
                }
            };
            actionResult = await f.NewProjectKey().StartNewProjectKeyAsync(Ct);
            fired.ShouldBeTrue("the action reached the salt");
            clearResult = await queuedClear.ShouldNotBeNull();
        }

        f.Rows.Hooked.BeforeMove = null;
        clearResult.ShouldBe(ClearResult.Done);
        actionResult.ShouldBe(NewProjectKeyResult.Created);
        f.Fs.File.Exists(f.Rows.SaltPath).ShouldBeTrue("the salt exists");
        f.Fs.File.Exists(ClearedJsonPath(f)).ShouldBeTrue("cleared.json holds the Clear time: nothing is left to resurrect it from the record alone");
        ClearedJson(f).ShouldBe(Watermark);
        ClearedAtOfConsents(f).ShouldBe(Watermark);
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeFalse();
        s.Stored().ShouldBeEmpty("the month rows are gone");

        await s.PassOnlyAsync();

        s.Stored().ShouldNotBeEmpty("control: the unit after the Clear is written");
        s.StoredTurns().ShouldBe(1, "only the unit after the Clear is written, in both orders");
    }

    [Fact]
    public async Task NewProjectKey_WithdrawalInFlight_ActionQueuedBehindIt_NothingRemains()
    {
        await ControlActionCreatesAsync();
        var s = await GivenAsync(removeFolder: false);
        var f = s.Fx;
        f.Fs.File.Exists(f.Rows.SaltPath).ShouldBeTrue("precondition: the salt exists, so the withdrawal has something to delete");
        var fired = false;
        string? atFirstDelete = null;
        Task<NewProjectKeyResult>? action = null;

        // The withdrawal's first step writes the answer; at that move the action is called directly (no Task.Run), so its reads before the
        // gate happen here, before any delete, in every run. It then waits for the withdrawal to finish.
        f.Rows.Hooked!.BeforeMove = (_, destination) =>
        {
            if (!fired && destination == f.ConsentsPath)
            {
                fired = true;
                action = f.NewProjectKey().StartNewProjectKeyAsync(Ct);
            }
        };
        f.Rows.Hooked.BeforeDelete = _ => atFirstDelete ??= f.ReadConsents();
        f.Rows.HookedDir!.BeforeDirectoryDelete = _ => atFirstDelete ??= f.ReadConsents();

        (await f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct)).ShouldBeDone();
        fired.ShouldBeTrue("the withdrawal wrote its answer");
        var result = await action.ShouldNotBeNull();

        result.ShouldBe(NewProjectKeyResult.NotGiven);
        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.Withdrawn);
        f.Fs.File.Exists(f.Rows.SaltPath).ShouldBeFalse("no salt");
        f.Fs.Directory.Exists(f.Folder).ShouldBeFalse("no snapshots folder");
        atFirstDelete.ShouldNotBeNull();
        f.ReadConsents().ShouldBe(atFirstDelete, "consents.json is the withdrawal's own result, byte for byte");
        f.AllFiles().Where(n => n != "snapshots.lock").ShouldBe(
            ["consents.json", "notes.txt"],
            "snapshots.lock is excluded only for #650: RunExclusiveAsync reads lockExisted before the gate, so a call queued behind a withdrawal can re-create the lock");
    }

    [Fact]
    public async Task NewProjectKey_WithdrawalInFlight_WithdrawalQueuedBehindAction_NothingRemains()
    {
        var s = await GivenAsync(removeFolder: true);
        var f = s.Fx;
        var fired = false;
        Task<ConsentChangeResult>? withdrawal = null;
        f.Rows.Hooked!.BeforeMove = (_, destination) =>
        {
            if (!fired && destination == f.Rows.SaltPath)
            {
                fired = true;
                withdrawal = Task.Run(() => f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct));
            }
        };

        var result = await f.NewProjectKey().StartNewProjectKeyAsync(Ct);
        fired.ShouldBeTrue("the action reached the salt");
        (await withdrawal.ShouldNotBeNull()).ShouldBeDone();

        result.ShouldBe(NewProjectKeyResult.Created, "the action ran first");
        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.Withdrawn);
        f.Fs.File.Exists(f.Rows.SaltPath).ShouldBeFalse("the withdrawal deleted the new salt");
        f.AllFiles().ShouldBe(["consents.json", "notes.txt"]);
    }

    [Fact]
    public async Task NewProjectKey_PassInFlight_OldSaltBatchRefused_NextPassWritesNewSalt()
    {
        var s = new WriterScenario();
        var f = s.Fx;
        await s.GiveHistoryAsync();
        s.Main(Settled, TwoSidedSession());
        (await f.NewClear(new FixedClock(Watermark)).ClearAsync(Ct)).ShouldBe(ClearResult.Done);
        ClearedJson(f).ShouldBe(Watermark);
        ClearedAtOfConsents(f).ShouldBe(Watermark);
        var oldSaltId = await SaltIdAsync(f);
        s.Stored().ShouldBeEmpty("precondition: nothing is stored yet");

        // The salt goes and the user starts a new key while the batch is already built (outside the store's hold).
        NewProjectKeyResult? during = null;
        s.Store.UpsertOverride = () =>
        {
            f.Fs.File.Delete(f.Rows.SaltPath);
            during = f.NewProjectKey().StartNewProjectKeyAsync(Ct).GetAwaiter().GetResult();
            return null;
        };

        await s.PassOnlyAsync();

        during.ShouldBe(NewProjectKeyResult.Created, "the action ran while the pass was in flight");
        var call = s.Store.Upserts.Single();
        call.BuiltAt.ShouldBeGreaterThan(Watermark, "precondition: the batch was built after the Clear time in cleared.json");
        call.BuiltAt.ShouldBeGreaterThan(ClearedAtOfConsents(f)!.Value, "precondition: and after the Clear time in the record");
        s.Store.Results.Single().Result.ShouldBe(SnapshotStoreResult.SaltMismatch, "the batch carries the old salt");
        s.Stored().ShouldBeEmpty("nothing of the old-salt batch is written");
        var newSaltId = await SaltIdAsync(f);
        newSaltId.ShouldNotBe(oldSaltId);

        s.Store.UpsertOverride = null;
        await s.PassOnlyAsync();

        s.Stored().ShouldNotBeEmpty("control: the next pass writes");
        s.Stored().ShouldAllBe(r => r.SaltId == newSaltId);
        s.StoredTurns().ShouldBe(1, "only the unit after the Clear");
    }

    [Fact]
    public async Task NewProjectKey_PendingClearMarker_RefusedUntilStartupFinishesClear()
    {
        var s = await GivenAsync(removeFolder: false);
        var f = s.Fx;
        f.Fs.File.Delete(f.Rows.SaltPath);
        await f.Snapshots.RunExclusiveAsync(steps => steps.WriteClearMarker(Watermark), Ct);
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeTrue("precondition: a Clear began and did not finish");
        var before = FolderBytes(f);
        var markerBefore = f.Fs.File.ReadAllText(f.Rows.MarkerPath);
        var consentsBefore = f.ReadConsents();

        (await f.NewProjectKey().StartNewProjectKeyAsync(Ct)).ShouldBe(NewProjectKeyResult.ClearPending);

        f.Fs.File.Exists(f.Rows.SaltPath).ShouldBeFalse("right after the refusal no salt was written");
        FolderBytes(f).ShouldBe(before);
        f.Fs.File.ReadAllText(f.Rows.MarkerPath).ShouldBe(markerBefore);
        f.ReadConsents().ShouldBe(consentsBefore);

        // Start-up finishes the Clear, and the action then works.
        await f.Service.StartAsync(Ct);
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeFalse("start-up finished the Clear");
        ClearedJson(f).ShouldBe(Watermark);
        ClearedAtOfConsents(f).ShouldBe(Watermark);

        (await f.NewProjectKey().StartNewProjectKeyAsync(Ct)).ShouldBe(NewProjectKeyResult.Created);

        ClearedJson(f).ShouldBe(Watermark);
        await s.PassOnlyAsync();
        s.Stored().ShouldNotBeEmpty("control: the unit after the Clear is written");
        s.StoredTurns().ShouldBe(1, "only the unit after the Clear");
    }

    [Fact]
    public async Task SaltMissingWhileGiven_NoUserAction_NoSaltCreated()
    {
        var s = await GivenAsync(removeFolder: true);
        var f = s.Fx;
        void NoFolder(string step) => f.Fs.Directory.Exists(f.Folder).ShouldBeFalse("no snapshots folder, so no salt, after " + step);

        await f.Service.StartAsync(Ct);
        NoFolder("start-up");

        await s.PassOnlyAsync();
        NoFolder("a first pass");
        await s.PassOnlyAsync();
        NoFolder("a second pass");

        // A salt written here would fail on the cached folder state; the assertion below must say so, not an unhandled exception.
        await Should.NotThrowAsync(f.GiveHistoryAsync);
        NoFolder("a re-give of usage-history");

        (await f.NewClear(new FixedClock(Watermark)).ClearAsync(Ct)).ShouldBe(ClearResult.Done);
        NoFolder("a Clear");
        ClearedAtOfConsents(f).ShouldBe(Watermark, "the Clear kept its time in the record");

        await s.PassOnlyAsync();
        NoFolder("a pass after the Clear");

        (await f.NewProjectKey().StartNewProjectKeyAsync(Ct)).ShouldBe(NewProjectKeyResult.Created, "control: only the user's action creates the salt");
        f.Fs.File.Exists(f.Rows.SaltPath).ShouldBeTrue();
        f.Fs.File.Exists(ClearedJsonPath(f)).ShouldBeTrue("the action copied the Clear time from the record");
        ClearedJson(f).ShouldBe(Watermark);
    }

    [Theory]
    [InlineData("record-missing")]
    [InlineData("record-unreadable")]
    public async Task NewProjectKey_ConsentRecordMissingOrUnreadable_NotGivenNothingWritten(string state)
    {
        var s = await GivenAsync(removeFolder: true);
        var f = s.Fx;
        if (state == "record-missing")
        {
            f.Fs.File.Delete(f.ConsentsPath);
        }
        else
        {
            f.WriteRoot("consents.json", "{ not json");
        }

        var files = f.AllFiles();
        var bytes = files.ToDictionary(n => n, n => Convert.ToBase64String(f.Fs.File.ReadAllBytes(f.Fs.Path.Combine(f.Root, n))));
        var parsed = s.ParseCount;

        (await f.NewProjectKey().StartNewProjectKeyAsync(Ct)).ShouldBe(NewProjectKeyResult.NotGiven);

        f.AllFiles().ShouldBe(files, "right after the refusal the data root is as it was");
        f.AllFiles().ToDictionary(n => n, n => Convert.ToBase64String(f.Fs.File.ReadAllBytes(f.Fs.Path.Combine(f.Root, n)))).ShouldBe(bytes);
        f.Fs.Directory.Exists(f.Folder).ShouldBeFalse();

        await s.PassOnlyAsync();

        s.ParseCount.ShouldBe(parsed, "a pass reads nothing and writes nothing");
        f.Fs.Directory.Exists(f.Folder).ShouldBeFalse();
        f.Fs.File.Exists(f.Rows.SaltPath).ShouldBeFalse();
    }
}
