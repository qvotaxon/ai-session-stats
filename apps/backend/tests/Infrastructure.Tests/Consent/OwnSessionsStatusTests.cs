using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Infrastructure.Consent;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Consent.OwnSessionsFixture;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>What the consent screens need from the own-sessions check (issue #657).</summary>
public sealed class OwnSessionsStatusTests
{
    private static OwnSessionsStatusReader ReaderOf(OwnSessionsFixture o) => new(o.Folders, o.Fx.Store, o.Key);

    private static async Task GiveAsync(OwnSessionsFixture o, params ConfirmedKind[] kinds) =>
        (await o.Service.GiveAsync(ConsentKinds.UsageHistory, Shown(kinds: kinds), CancellationToken.None)).ShouldBe(ConsentChangeResult.Done);

    [Fact]
    public void Status_NoFlag_NothingNeeded()
    {
        var status = ReaderOf(new OwnSessionsFixture()).Read();

        status.FlagRaised.ShouldBeFalse();
        status.Confirmable.ShouldBeTrue();
        status.CoveredByLatestGive.ShouldBeFalse();
        status.RaisedKinds.ShouldBeEmpty();
    }

    [Fact]
    public void Status_FlagRaisedNotGiven_ListsTheRaisedKindsPerSource()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = Raised(ClaudeOtherOwner(), CopilotOtherOwner(), new(OwnFolderSource.Claude, OwnFolderResult.OtherOwner, ClaudeFinal + "2"));

        var status = ReaderOf(o).Read();

        status.FlagRaised.ShouldBeTrue();
        status.Confirmable.ShouldBeTrue();
        status.CoveredByLatestGive.ShouldBeFalse();
        status.RaisedKinds.ShouldBe([ClaudeKind(), CopilotKind()]);
    }

    [Fact]
    public async Task Status_GivenAndCovered_NotNeeded()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = Raised(ClaudeOtherOwner());
        await GiveAsync(o, ClaudeKind());

        var status = ReaderOf(o).Read();

        status.FlagRaised.ShouldBeTrue();
        status.CoveredByLatestGive.ShouldBeTrue();
    }

    [Fact]
    public async Task Status_GivenAndNotCovered_ConfirmationNeeded()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = Raised(ClaudeOtherOwner());
        await GiveAsync(o, ClaudeKind());
        o.Folders.Reading = Raised(ClaudeOtherOwner(ClaudeFinal + "-moved"));

        var status = ReaderOf(o).Read();

        status.FlagRaised.ShouldBeTrue();
        status.CoveredByLatestGive.ShouldBeFalse();
    }

    [Fact]
    public void Status_Unconfirmable_ConfirmableFalseAndKindsListed()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = Raised(ClaudeOtherOwner(path: null));

        var status = ReaderOf(o).Read();

        status.Confirmable.ShouldBeFalse();
        status.RaisedKinds.ShouldBe([ClaudeKind()]);
    }

    [Fact]
    public void Status_ReadingFailed_NotConfirmableAndNoKinds()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = new(new FolderFlags(false, false, false, false) { NeedsOwnSessionsConfirmation = true }, [], false);

        var status = ReaderOf(o).Read();

        (status.FlagRaised, status.Confirmable, status.RaisedKinds.Count).ShouldBe((true, false, 0));
    }

    [Fact]
    public async Task Status_HoldsNoPathOrHash()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = Raised(ClaudeOtherOwner());
        await GiveAsync(o, ClaudeKind());

        var text = ReaderOf(o).Read().ToString() + string.Concat(ReaderOf(o).Read().RaisedKinds.Select(k => k.ToString()));

        text.ShouldNotContain("Volume");
        text.ShouldNotContain("example-user");
        o.Key.Read(out var key);
        text.ShouldNotContain(FolderConfirmationHash.Compute(key!, "claude", ClaudeFinal));
    }

    [Fact]
    public void Status_Read_CreatesNoFileAndNoDataRoot()
    {
        var o = new OwnSessionsFixture();
        o.Folders.Reading = Raised(ClaudeOtherOwner());

        ReaderOf(o).Read();

        o.Fx.AllFiles().ShouldBeEmpty();
        o.Fx.Fs.Directory.Exists(o.Fx.Root).ShouldBeFalse();
    }

    [Fact]
    public void Status_FromTheContainer_IsRegistered()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        services.AddLogging();
        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new SessionInsights.Application.Common.SessionInsightsOptions()));
        services.AddInfrastructure();
        using var provider = services.BuildServiceProvider();

        Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<IOwnSessionsStatus>(provider)
            .ShouldBeOfType<OwnSessionsStatusReader>();
    }
}
