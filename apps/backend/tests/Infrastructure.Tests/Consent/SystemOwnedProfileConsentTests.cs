using System.IO.Abstractions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.UsageHistory;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Tests.Common;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>Consent with one or both CLIs not installed, in a profile folder that SYSTEM owns (issue #751).</summary>
public sealed class SystemOwnedProfileConsentTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static FolderFlagsReader Reader(SystemOwnedProfile profile) => FolderFlagsReader.FromInspection(
        Options.Create(new SessionInsightsOptions()),
        profile.Inspect,
        _ => false,
        new ListLogger<FolderFlagsReader>(),
        () => @"C:\Users\example-user");

    private static FolderConfirmationKey Key(ConsentFixture fx) =>
        new(fx.Fs, Options.Create(new SessionInsightsOptions { DataRoot = fx.Root }), fx.FileAccess);

    [Theory]
    [InlineData]
    [InlineData(".claude")]
    [InlineData(".copilot")]
    public async Task ConsentView_CliFolderMissing_AsksWithoutNotices(params string[] installed)
    {
        var fx = new ConsentFixture();
        var reader = Reader(new SystemOwnedProfile(installed));
        var handler = new GetUsageHistoryConsentQueryHandler(
            fx.Service,
            new OwnSessionsStatusReader(reader, fx.Store, Key(fx)),
            new UsageHistoryFiles(fx.Store, fx.Fs, reader),
            fx.Catalogue);

        var view = await handler.Handle(new GetUsageHistoryConsentQuery(), Ct);

        view.UsageHistory.Asks.ShouldBeTrue();
        view.OwnSessions.Notices.ShouldBeEmpty();
        view.OwnSessions.Block.ShouldBeNull();
        reader.ReadSources().Flags.NeedsOwnSessionsConfirmation.ShouldBeFalse();
    }

    [Theory]
    [InlineData(".claude")]
    [InlineData(".copilot")]
    public async Task Gate_CliFolderDisappearsAfterGive_StaysOpen(string removed)
    {
        var fx = new ConsentFixture();
        var profile = new SystemOwnedProfile(".claude", ".copilot");
        var key = Key(fx);
        var reader = Reader(profile);
        var service = new ConsentService(fx.Store, fx.Reader, fx.Snapshots, fx.Catalogue, fx.Clock, reader, key);
        (await service.GiveAsync(ConsentKinds.UsageHistory, OwnSessionsFixture.Shown(), Ct)).ShouldBe(ConsentChangeResult.Done);
        var gate = new OwnSessionsConsentGate(fx.Gate, fx.Store, reader, key, new ListLogger<OwnSessionsConsentGate>());

        profile.Installed.Remove(removed);

        gate.IsGiven(ConsentKinds.UsageHistory).ShouldBeTrue();
    }
}
