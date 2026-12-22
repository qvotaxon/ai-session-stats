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
/// The user's action "start a new project key" (#641) at writer level: the real consent layer, store, reader and writer pass run on a mock
/// file system. After the action a pass writes only the units at or after the Clear watermark, and writes nothing before the user asks.
/// Every assertion about the action's own effect comes right after it, before a later pass can hide it.
/// </summary>
public sealed class UsageHistoryProjectKeyWriterTests
{
    private static readonly TimeSpan Settled = TimeSpan.FromMinutes(30);
    private static readonly CancellationToken Ct = CancellationToken.None;

    /// <summary>The Clear: 20 December, 10:30 UTC.</summary>
    private static readonly DateTimeOffset Watermark = new(2026, 12, 20, 10, 30, 0, TimeSpan.Zero);

    private static string T(int minute, int hour = 10) => D(20, hour, minute, 12);

    /// <summary>One message before the Clear and one after it.</summary>
    private static string[] TwoSidedSession() => [Usr(T(0)), Asst(T(10), "m0"), Usr(T(35)), Asst(T(40), "m1")];

    private static string[] Names(WriterScenario s) => [.. s.Fx.Rows.StoredNames("2026-12").Select(n => n.Name).Order()];

    private static string SaltOf(ConsentFixture f) => f.Fs.File.ReadAllText(f.Rows.SaltPath);

    private static async Task<string> SaltIdAsync(ConsentFixture f) => (await f.Snapshots.GetProjectHasherAsync(Ct))!.SaltId;

    /// <summary>Every file of the snapshots folder with its bytes.</summary>
    private static Dictionary<string, string> FolderBytes(ConsentFixture f) =>
        f.Rows.FilesUnderFolder().ToDictionary(n => n, n => Convert.ToBase64String(f.Fs.File.ReadAllBytes(f.Fs.Path.Combine(f.Folder, n))));

    /// <summary>A given history, a settled transcript written and cleared at the watermark; one pass has stored the unit after it.</summary>
    private static async Task<WriterScenario> ClearedAsync(string[] session, bool names = false)
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        if (names)
        {
            (await s.Fx.Service.GiveAsync(ConsentKinds.AgentNames, Ct)).ShouldBeDone();
        }

        s.Main(Settled, session);
        await s.PassOnlyAsync();
        s.StoredTurns().ShouldBe(2, "control: before the Clear both units are written");
        (await s.Fx.NewClear(new FixedClock(Watermark)).ClearAsync(Ct)).ShouldBe(ClearResult.Done);
        await s.PassOnlyAsync();
        s.StoredTurns().ShouldBe(1, "control: while the Clear holds, only the unit after it is written");
        ClearedJson(s.Fx).ShouldBe(Watermark);
        ClearedAtOfConsents(s.Fx).ShouldBe(Watermark);
        return s;
    }

    [Fact]
    public async Task NewProjectKey_FolderRemovedAfterClear_PassWritesOnlyUnitsAfterWatermark()
    {
        var s = await ClearedAsync(TwoSidedSession());
        var f = s.Fx;
        var oldSaltId = await SaltIdAsync(f);
        f.Fs.Directory.Delete(f.Folder, recursive: true);

        var parsed = s.ParseCount;
        await s.PassOnlyAsync();
        f.Fs.Directory.Exists(f.Folder).ShouldBeFalse("a paused pass creates no folder");
        s.ParseCount.ShouldBe(parsed, "a paused pass parses nothing");
        s.Stored().ShouldBeEmpty();

        (await f.NewProjectKey().StartNewProjectKeyAsync(Ct)).ShouldBe(NewProjectKeyResult.Created);

        f.Rows.FilesUnderFolder().ShouldBe(["cleared.json", "salt.json"], "right after the action: the watermark copy and the new salt, no rows");
        ClearedJson(f).ShouldBe(Watermark);
        ClearedAtOfConsents(f).ShouldBe(Watermark);
        var newSaltId = await SaltIdAsync(f);
        newSaltId.ShouldNotBe(oldSaltId);

        await s.PassOnlyAsync();

        var calls = s.Reader.Options.Skip(parsed).ToList();
        calls.ShouldNotBeEmpty("the session is read again under the new salt");
        calls.ShouldAllBe(o => o.NotBefore == Watermark);
        s.StoredTurns().ShouldBe(1, "the unit after the Clear is written, the one before it never comes back");
        var rows = s.Stored();
        rows.ShouldNotBeEmpty();
        rows.ShouldAllBe(r => r.SaltId == newSaltId);
    }

    [Fact]
    public async Task NewProjectKey_SaltRemovedRowsKept_CompleteReadRestampsNewSalt()
    {
        // No Restart between the first pass and the action: the pass remembers the settled session, so only the new salt id of its epoch
        // can make it read the session again.
        var s = await ClearedAsync(TwoSidedSession());
        var f = s.Fx;
        var oldSaltId = await SaltIdAsync(f);
        s.Stored().ShouldNotBeEmpty();
        s.Stored().ShouldAllBe(r => r.SaltId == oldSaltId);
        f.Fs.File.Delete(f.Rows.SaltPath);
        var rowsBefore = FolderBytes(f);
        var parsed = s.ParseCount;

        await s.PassOnlyAsync();
        s.ParseCount.ShouldBe(parsed, "a paused pass parses nothing");

        (await f.NewProjectKey().StartNewProjectKeyAsync(Ct)).ShouldBe(NewProjectKeyResult.Created);

        var newSaltId = await SaltIdAsync(f);
        newSaltId.ShouldNotBe(oldSaltId);
        var afterAction = FolderBytes(f);
        afterAction.Keys.Order().ShouldBe([.. rowsBefore.Keys.Append("salt.json").Order()]);
        afterAction.Where(p => p.Key != "salt.json").ShouldBe(rowsBefore, ignoreOrder: true);
        s.Stored().ShouldAllBe(r => r.SaltId == oldSaltId, "right after the action the rows still carry the old salt id");

        await s.PassOnlyAsync();

        s.ParseCount.ShouldBeGreaterThan(parsed, "a new salt id is a new epoch: the settled session is read again");
        s.Stored().ShouldNotBeEmpty();
        s.Stored().ShouldAllBe(r => r.SaltId == newSaltId);
        s.StoredTurns().ShouldBe(1, "still only the unit after the Clear");
    }

    [Fact]
    public async Task NewProjectKey_ThenLostRecord_WatermarkKept()
    {
        var s = await ClearedAsync(TwoSidedSession());
        var f = s.Fx;
        f.Fs.Directory.Delete(f.Folder, recursive: true);

        (await f.NewProjectKey().StartNewProjectKeyAsync(Ct)).ShouldBe(NewProjectKeyResult.Created);

        f.Fs.File.Exists(ClearedJsonPath(f)).ShouldBeTrue("right after the action cleared.json holds the Clear time again");
        ClearedJson(f).ShouldBe(Watermark);
        var salt = SaltOf(f);

        // The record is lost and the user gives again: a lost-record grant keeps the salt and writes no clearedAt into the new record.
        f.Fs.File.Delete(f.ConsentsPath);
        await f.GiveHistoryAsync();
        s.Restart();

        SaltOf(f).ShouldBe(salt, "no new salt");
        ClearedAtOfConsents(f).ShouldBeNull("the new record carries no clearedAt: cleared.json is the only copy");
        ClearedJson(f).ShouldBe(Watermark);

        // A unit after the Clear is new, and the control: it is written.
        s.Main(Settled, [.. TwoSidedSession(), Usr(T(50)), Asst(T(55), "m2")]);
        await s.PassOnlyAsync();

        s.StoredTurns().ShouldBe(2, "the units after the Clear are written (the control); the one before it does not come back");
    }

    [Fact]
    public async Task NewProjectKey_NoClearEver_BackfillsPresentTranscripts()
    {
        // The control for the other tests: with no Clear anywhere, a new project key does back-fill what is on disk.
        var s = new WriterScenario();
        var f = s.Fx;
        await s.GiveHistoryAsync();
        s.Main(Settled, TwoSidedSession());
        await s.PassOnlyAsync();
        s.StoredTurns().ShouldBe(2);
        ClearedAtOfConsents(f).ShouldBeNull();
        f.Fs.File.Exists(ClearedJsonPath(f)).ShouldBeFalse();
        f.Fs.Directory.Delete(f.Folder, recursive: true);
        var parsed = s.ParseCount;
        await s.PassOnlyAsync();
        f.Fs.Directory.Exists(f.Folder).ShouldBeFalse("a paused pass creates no folder");

        (await f.NewProjectKey().StartNewProjectKeyAsync(Ct)).ShouldBe(NewProjectKeyResult.Created);

        f.Rows.FilesUnderFolder().ShouldBe(["salt.json"], "right after the action: no Clear time to copy, so no cleared.json");
        ClearedAtOfConsents(f).ShouldBeNull();

        await s.PassOnlyAsync();

        var calls = s.Reader.Options.Skip(parsed).ToList();
        calls.ShouldNotBeEmpty();
        calls.ShouldAllBe(o => o.NotBefore == null);
        s.StoredTurns().ShouldBe(2, "both units are written");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NewProjectKey_AgentNamesStates_NamesFollowWatermarkAndConsent(bool namesGiven)
    {
        string[] session =
        [
            Usr(T(0)), Asst(T(10), "m0", tools: Tools(SkillUse("t1", "skill-old"))),
            Usr(T(35)), Asst(T(40), "m1", tools: Tools(SkillUse("t2", "skill-new"))),
        ];
        var s = new WriterScenario();
        var f = s.Fx;
        await s.GiveHistoryAsync();
        if (namesGiven)
        {
            (await f.Service.GiveAsync(ConsentKinds.AgentNames, Ct)).ShouldBeDone();
        }
        else
        {
            (await f.Service.DeclineAsync(ConsentKinds.AgentNames, Ct)).ShouldBeDone();
        }

        s.Main(Settled, session);
        await s.PassOnlyAsync();
        Names(s).ShouldBe(namesGiven ? ["skill-new", "skill-old"] : [], "control: before the Clear every name consented to is written");
        (await f.NewClear(new FixedClock(Watermark)).ClearAsync(Ct)).ShouldBe(ClearResult.Done);
        await s.PassOnlyAsync();
        Names(s).ShouldBe(namesGiven ? ["skill-new"] : [], "control: after the Clear only the name after it is written");
        s.StoredTurns().ShouldBe(1);
        f.Fs.Directory.Exists(f.Rows.NamesFolder).ShouldBe(namesGiven);
        f.Fs.File.Delete(f.Rows.SaltPath);
        var before = FolderBytes(f);
        var stateBefore = f.Service.StateOf(ConsentKinds.AgentNames);

        (await f.NewProjectKey().StartNewProjectKeyAsync(Ct)).ShouldBe(NewProjectKeyResult.Created);

        f.Fs.Directory.Exists(f.Rows.NamesFolder).ShouldBe(namesGiven, "right after the action the names folder is as it was");
        FolderBytes(f).Where(p => p.Key != "salt.json").ShouldBe(before, ignoreOrder: true);
        f.Service.StateOf(ConsentKinds.AgentNames).ShouldBe(stateBefore);

        await s.PassOnlyAsync();

        Names(s).ShouldBe(namesGiven ? ["skill-new"] : [], "names follow the watermark and the consent: the cleared name never comes back");
        s.StoredTurns().ShouldBe(1);
        f.Service.StateOf(ConsentKinds.AgentNames).ShouldBe(stateBefore);
    }
}
