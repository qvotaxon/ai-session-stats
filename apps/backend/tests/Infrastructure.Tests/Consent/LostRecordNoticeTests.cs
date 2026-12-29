using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.UsageHistory;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Tests.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>A lost consent record over real files and the start-up steps (#711): the user is told, and nothing is changed until they choose.</summary>
public sealed class LostRecordNoticeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class PlainFlags : IFolderFlagsReader
    {
        public FolderFlags Read() => new(false, false, false, false);
    }

    private static async Task<string[]> NoticeIdsAsync(ConsentFixture fx)
    {
        var key = new FolderConfirmationKey(fx.Fs, Options.Create(new SessionInsightsOptions { DataRoot = fx.Root }), fx.FileAccess);
        var handler = new GetUsageHistoryConsentQueryHandler(
            fx.Service,
            new OwnSessionsStatusReader(new FakeOwnFolders(), fx.Store, key),
            new UsageHistoryFiles(fx.Store, fx.Fs, new PlainFlags()),
            fx.Catalogue);
        var view = await handler.Handle(new GetUsageHistoryConsentQuery(), Ct);
        return [.. view.OwnSessions.Notices.Select(notice => notice.Id)];
    }

    private static async Task<ConsentFixture> WithHistoryAndNamesAsync()
    {
        var fx = new ConsentFixture();
        await fx.GiveBothAsync();
        var slice = await fx.SliceAsync();
        await fx.Snapshots.UpsertAsync(
            [slice], [new NameRecord(slice.ContributionId, NameKinds.Skill, "review", 1)], StoreFixture.SessionsOf([slice]), StoreFixture.Built, Ct);
        return fx;
    }

    [Fact]
    public async Task DamagedRecord_SaysSoBeforeAndAfterTheStartThatPutsItAside()
    {
        var fx = await WithHistoryAndNamesAsync();
        fx.Fs.File.WriteAllText(fx.ConsentsPath, "{ not json");

        (await NoticeIdsAsync(fx)).ShouldContain("record-lost");
        await fx.Service.StartAsync(Ct);

        fx.AsideFiles().Count.ShouldBe(1);
        (await NoticeIdsAsync(fx)).ShouldContain("record-lost");
    }

    [Fact]
    public async Task DamagedRecord_StartKeepsEveryStoredFileAsItWasAndWritesNothingNew()
    {
        var fx = await WithHistoryAndNamesAsync();
        fx.Fs.File.WriteAllText(fx.ConsentsPath, "{ not json");
        var before = fx.AllFiles().Where(file => file != "consents.json")
            .ToDictionary(file => file, file => fx.Fs.File.ReadAllText(fx.Fs.Path.Combine(fx.Root, file)));

        await fx.Service.StartAsync(Ct);
        await fx.UpsertAsync(await fx.SliceAsync("s2"));

        var after = fx.AllFiles().Where(file => !file.StartsWith("consents.unreadable-", System.StringComparison.Ordinal))
            .ToDictionary(file => file, file => fx.Fs.File.ReadAllText(fx.Fs.Path.Combine(fx.Root, file)));
        after.ShouldBe(before, ignoreOrder: true);
    }

    [Fact]
    public async Task HistoryGivenAgain_NamesWithoutAnAnswerAreStillSaid()
    {
        var fx = await WithHistoryAndNamesAsync();
        fx.Fs.File.Delete(fx.ConsentsPath);

        await fx.GiveHistoryAsync();

        var ids = await NoticeIdsAsync(fx);
        ids.ShouldContain("names-record-lost");
        ids.ShouldNotContain("record-lost");
    }

    [Theory]
    [InlineData(AnalysisConsentKinds.AiPromptAnalysis, true)]
    [InlineData(AnalysisConsentKinds.AiPromptAnalysis, false)]
    [InlineData(AnalysisConsentKinds.BuildFolderSizes, true)]
    [InlineData(AnalysisConsentKinds.BuildFolderSizes, false)]
    [InlineData(AnalysisConsentKinds.RepositorySetup, true)]
    [InlineData(AnalysisConsentKinds.RepositorySetup, false)]
    [InlineData(AnalysisConsentKinds.GitHistory, true)]
    [InlineData(AnalysisConsentKinds.GitHistory, false)]
    public async Task AnalysisKindAnsweredFirst_TheHistoryQuestionAndItsNoticeStay(string kind, bool give)
    {
        var fx = await WithHistoryAndNamesAsync();
        fx.Versions[kind] = 1;
        fx.Fs.File.Delete(fx.ConsentsPath);

        var answer = give ? await fx.Service.GiveAsync(kind, Ct) : await fx.Service.DeclineAsync(kind, Ct);

        answer.ShouldBe(ConsentChangeResult.Done);
        fx.Service.PromptAsks(ConsentKinds.UsageHistory).ShouldBeTrue();
        (await NoticeIdsAsync(fx)).ShouldContain("record-lost");
    }

    [Theory]
    [InlineData(ConsentKinds.UsageHistory)]
    [InlineData(ConsentKinds.AgentNames)]
    public async Task Withdraw_AfterALostRecord_EndsTheNotices(string kind)
    {
        var fx = await WithHistoryAndNamesAsync();
        fx.Fs.File.Delete(fx.ConsentsPath);
        if (kind == ConsentKinds.AgentNames)
        {
            await fx.GiveHistoryAsync();
        }

        (await fx.Service.WithdrawAsync(kind, Ct)).ShouldBe(ConsentChangeResult.Done);

        (await NoticeIdsAsync(fx)).ShouldNotContain(id => id.EndsWith("record-lost", System.StringComparison.Ordinal));
    }
}
