using System.IO.Abstractions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.UsageHistory;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Infrastructure.Consent;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>The consent view's handler over the real consent layer (#555): the form follows the stored rows and a read writes nothing.</summary>
public sealed class GetUsageHistoryConsentTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class PlainFlags : IFolderFlagsReader
    {
        public FolderFlags Read() => new(false, false, false, false);
    }

    private static GetUsageHistoryConsentQueryHandler Handler(ConsentFixture fx)
    {
        var key = new FolderConfirmationKey(fx.Fs, Options.Create(new SessionInsightsOptions { DataRoot = fx.Root }), fx.FileAccess);
        return new GetUsageHistoryConsentQueryHandler(
            fx.Service,
            new OwnSessionsStatusReader(new FakeOwnFolders(), fx.Store, key),
            new UsageHistoryFiles(fx.Store, fx.Fs, new PlainFlags()),
            fx.Catalogue);
    }

    [Fact]
    public async Task Handle_FreshInstall_AsksForHistoryOnlyAndCreatesNothing()
    {
        var fx = new ConsentFixture();

        var view = await Handler(fx).Handle(new GetUsageHistoryConsentQuery(), Ct);

        view.UsageHistory.State.ShouldBe("not-asked");
        view.UsageHistory.Asks.ShouldBeTrue();
        view.UsageHistory.Form.ShouldBe("normal");
        view.AgentNames.Asks.ShouldBeFalse();
        view.OwnSessions.Notices.ShouldBeEmpty();
        fx.Fs.Directory.Exists(fx.Root).ShouldBeFalse();
    }

    [Fact]
    public async Task Handle_StoredRows_GivesTheStoredDataFormForThatKindOnly()
    {
        var fx = new ConsentFixture();
        await fx.GiveHistoryAsync();
        await fx.UpsertAsync(await fx.SliceAsync());

        var view = await Handler(fx).Handle(new GetUsageHistoryConsentQuery(), Ct);

        view.UsageHistory.State.ShouldBe("given");
        view.UsageHistory.Form.ShouldBe("stored-data");
        view.AgentNames.Form.ShouldBe("normal");
        view.OwnSessions.Notices.ShouldBeEmpty();
    }

    [Fact]
    public async Task Handle_RowsWithoutARecord_SaysSo()
    {
        var fx = new ConsentFixture();
        await fx.GiveHistoryAsync();
        await fx.UpsertAsync(await fx.SliceAsync());
        fx.Fs.File.Delete(fx.ConsentsPath);

        var view = await Handler(fx).Handle(new GetUsageHistoryConsentQuery(), Ct);

        view.UsageHistory.State.ShouldBe("record-missing");
        view.UsageHistory.Asks.ShouldBeTrue();
        view.OwnSessions.Notices.ShouldContain(notice => notice.Text == UsageHistoryMessages.StoredWithoutRecord);
    }
}
