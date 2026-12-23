using System;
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

/// <summary>A file of somebody else's under one of the app's names is not there for the store, so it does not stop the storing (issue #695).</summary>
public sealed class UsageHistoryForeignFilesDoNotStopTests
{
    private static readonly TimeSpan Settled = TimeSpan.FromMinutes(30);
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly DateTimeOffset Watermark = new(2026, 12, 20, 10, 30, 0, TimeSpan.Zero);

    private static string T(int minute) => D(20, 10, minute, 12);

    private static string[] TwoSidedSession() => [Usr(T(0)), Asst(T(10), "m0"), Usr(T(35)), Asst(T(40), "m1")];

    [Fact]
    public async Task WriterPass_AfterAGiveWithForeignFiles_StoresRows()
    {
        var s = new WriterScenario();
        var f = s.Fx;
        await s.GiveHistoryAsync();
        foreach (var name in new[] { "salt.json", "index.json", "cleared.json", "write-pending.json", "2026-12.jsonl" })
        {
            f.WriteFolder(name, "{\"other\":1}");
        }

        (await f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct)).ShouldBeDoneResult();
        await s.GiveHistoryAsync();
        s.Main(Settled, TwoSidedSession());

        await s.PassOnlyAsync();

        s.StoredTurns().ShouldBe(2);
    }

    [Fact]
    public async Task ForeignClearedJson_ClearTimeInTheRecord_NothingFromBeforeTheClearComesBack()
    {
        var s = new WriterScenario();
        var f = s.Fx;
        await s.GiveHistoryAsync();
        s.Main(Settled, TwoSidedSession());
        await s.PassOnlyAsync();
        (await f.NewClear(new FixedClock(Watermark)).ClearAsync(Ct)).ShouldBe(ClearResult.Done);
        ClearedAtOfConsents(f).ShouldBe(Watermark);
        f.WriteFolder("cleared.json", "{\"other\":1}");
        s.Restart();
        s.Main(Settled, [.. TwoSidedSession(), Usr(T(50)), Asst(T(55), "m2")]);

        await s.PassOnlyAsync();

        s.StoredTurns().ShouldBe(2, "the two units after the Clear; the one before it does not come back");
        f.Fs.File.ReadAllText(ClearedJsonPath(f)).ShouldBe("{\"other\":1}");
    }

    [Fact]
    public async Task FormFor_OnlyForeignFilesUnderRowAndJournalNames_Normal_AndStoredDataWithOneOwnRow()
    {
        var f = new ConsentFixture();
        foreach (var name in new[] { "2026-12.jsonl", "names/2026-12.jsonl", "write-pending.json", "write-pending.json.tmp" })
        {
            f.WriteFolder(name, "{\"other\":1}");
        }

        (await f.Service.FormForAsync(ConsentKinds.UsageHistory, Ct)).ShouldBe(ConsentTextForm.Normal);
        (await f.Service.FormForAsync(ConsentKinds.AgentNames, Ct)).ShouldBe(ConsentTextForm.Normal);

        f.WriteFolder("2026-11.jsonl", "{\"contributionId\":\"a\"}\n");
        f.WriteFolder("names/2026-11.jsonl", "{\"contributionId\":\"a\"}\n");

        (await f.Service.FormForAsync(ConsentKinds.UsageHistory, Ct)).ShouldBe(ConsentTextForm.StoredData);
        (await f.Service.FormForAsync(ConsentKinds.AgentNames, Ct)).ShouldBe(ConsentTextForm.StoredData);
    }

    [Fact]
    public async Task ForeignIndexOverOurMonthFiles_PausesAsAMissingIndex_AndTheFileStays()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        (await f.UpsertAsync(await f.SliceAsync())).ShouldBe(SnapshotStoreResult.Written);
        f.WriteFolder("index.json", "{\"other\":1}");
        var before = f.Rows.FilesUnderFolder();

        (await f.UpsertAsync(await f.SliceAsync("s2"))).ShouldBe(SnapshotStoreResult.IndexUnreadable);

        f.Fs.File.ReadAllText(f.Rows.IndexPath).ShouldBe("{\"other\":1}");
        f.Rows.FilesUnderFolder().ShouldBe(before);
    }

    [Theory]
    [InlineData("index.json", SnapshotStoreResult.IndexUnreadable)]
    [InlineData("write-pending.json", SnapshotStoreResult.JournalUnreadable)]
    [InlineData("salt.json", SnapshotStoreResult.SaltUnreadable)]
    [InlineData("cleared.json", SnapshotStoreResult.WatermarkUnreadable)]
    public async Task DamagedFileOfOurs_StillPausesTheStore(string name, SnapshotStoreResult expected)
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        var row = await f.SliceAsync();
        f.WriteFolder(name, "{ damaged");

        (await f.UpsertAsync(row)).ShouldBe(expected);

        f.Fs.File.ReadAllText(f.Fs.Path.Combine(f.Folder, name)).ShouldBe("{ damaged");
    }

    [Theory]
    [InlineData("salt.json")]
    [InlineData("index.json")]
    [InlineData("cleared.json")]
    [InlineData("2026-12.jsonl")]
    public async Task DamagedFileOfOurs_StillMeansNoNewSalt(string name)
    {
        var f = new ConsentFixture();
        f.WriteFolder(name, "{ damaged");

        await f.GiveHistoryAsync();

        f.Rows.FilesUnderFolder().ShouldBe([name]);
        f.Fs.File.ReadAllText(f.Fs.Path.Combine(f.Folder, name)).ShouldBe("{ damaged");
    }
}
