using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Consent.OwnSessionsFixture;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>A raised folder flag closes the four analysis kinds, covered or not (issue #874).</summary>
public sealed class AnalysisConsentGateTests
{
    private const string History = ConsentKinds.UsageHistory;
    private const string Names = ConsentKinds.AgentNames;
    private const string Analysis = AnalysisConsentKinds.AiPromptAnalysis;

    private static System.Threading.CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> Kinds => new(AnalysisConsentKinds.All);

    private static (OwnSessionsConsentGate Gate, OwnSessionsFixture O, ListLogger<OwnSessionsConsentGate> Log) Arrange()
    {
        var o = new OwnSessionsFixture();
        foreach (var kind in AnalysisConsentKinds.All)
        {
            o.Fx.Versions[kind] = 1;
        }

        var log = new ListLogger<OwnSessionsConsentGate>();
        return (new OwnSessionsConsentGate(o.Fx.Gate, o.Fx.Store, o.Folders, o.Key, log), o, log);
    }

    private static async Task GiveAsync(OwnSessionsFixture o, string kind, params ConfirmedKind[] kinds) =>
        (await o.Service.GiveAsync(kind, Shown(kinds: kinds), Ct)).ShouldBe(ConsentChangeResult.Done);

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Gate_FlagRaised_ClosesTheKindUntilTheFlagIsGone(string kind)
    {
        var (gate, o, _) = Arrange();
        await GiveAsync(o, kind);
        // agent-names can only be given after usage-history.
        await GiveAsync(o, History);
        await GiveAsync(o, Names);
        gate.IsGiven(kind).ShouldBeTrue();

        o.Folders.Reading = Raised(ClaudeOtherOwner());
        gate.IsGiven(kind).ShouldBeFalse();
        gate.IsGiven(Names).ShouldBeTrue();

        o.Folders.Reading = NoFlag;
        gate.IsGiven(kind).ShouldBeTrue();
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Gate_FlagCoveredByTheHistoryGive_StillClosesTheKind(string kind)
    {
        var (gate, o, _) = Arrange();
        o.Folders.Reading = Raised(ClaudeOtherOwner());
        await GiveAsync(o, History, ClaudeKind());
        await GiveAsync(o, kind);

        gate.IsGiven(History).ShouldBeTrue();
        gate.IsGiven(kind).ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Gate_ReadingFails_ClosesTheKind(string kind)
    {
        var (gate, o, _) = Arrange();
        await GiveAsync(o, kind);
        o.Folders.Reading = new(new FolderFlags(false, false, false, false) { NeedsOwnSessionsConfirmation = true }, [], false);

        gate.IsGiven(kind).ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Gate_KindNotGiven_ReadsNoFolder(string kind)
    {
        var (gate, o, _) = Arrange();
        o.Folders.Reading = Raised(ClaudeOtherOwner());

        gate.IsGiven(kind).ShouldBeFalse();

        o.Folders.Reads.ShouldBe(0);
    }

    [Fact]
    public async Task Gate_PauseAndResume_LogOnceEachWithNoPath()
    {
        var (gate, o, log) = Arrange();
        await GiveAsync(o, Analysis);
        await GiveAsync(o, AnalysisConsentKinds.GitHistory);
        o.Folders.Reading = Raised(ClaudeOtherOwner());

        gate.IsGiven(Analysis);
        gate.IsGiven(AnalysisConsentKinds.GitHistory);
        log.Entries.Count.ShouldBe(1);
        o.Folders.Reading = NoFlag;
        gate.IsGiven(Analysis);
        gate.IsGiven(AnalysisConsentKinds.GitHistory);

        log.Entries.Select(e => e.Level).ShouldBe([LogLevel.Warning, LogLevel.Information]);
        log.Entries[0].Message.ShouldBe("The consents for AI analysis and data sources are paused: a source folder flag is raised.");
        log.Entries.ShouldAllBe(e => !e.Message.Contains("Volume") && !e.Message.Contains("example-user") && e.Exception == null);
    }

    [Fact]
    public async Task Gate_TheGroupAndUsageHistoryPauseApart()
    {
        var (gate, o, log) = Arrange();
        await GiveAsync(o, History);
        await GiveAsync(o, Analysis);
        o.Folders.Reading = Raised(ClaudeOtherOwner());

        gate.IsGiven(History).ShouldBeFalse();
        gate.IsGiven(Analysis).ShouldBeFalse();
        log.Entries.Count.ShouldBe(2);
        await GiveAsync(o, History, ClaudeKind());
        gate.IsGiven(History).ShouldBeTrue();
        gate.IsGiven(Analysis).ShouldBeFalse();

        log.Entries.Select(e => e.Level).ShouldBe([LogLevel.Warning, LogLevel.Warning, LogLevel.Information]);
    }
}
