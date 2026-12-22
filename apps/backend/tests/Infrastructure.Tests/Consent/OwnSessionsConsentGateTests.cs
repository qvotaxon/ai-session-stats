using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Consent.OwnSessionsFixture;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>The gate that pauses <c>usage-history</c> while a raised folder flag is not covered by the latest give (issue #657).</summary>
public sealed class OwnSessionsConsentGateTests
{
    private const string History = ConsentKinds.UsageHistory;
    private const string Names = ConsentKinds.AgentNames;

    private static (OwnSessionsConsentGate Gate, OwnSessionsFixture O, ListLogger<OwnSessionsConsentGate> Log) Arrange()
    {
        var o = new OwnSessionsFixture();
        var log = new ListLogger<OwnSessionsConsentGate>();
        return (new OwnSessionsConsentGate(o.Fx.Gate, o.Fx.Store, o.Folders, o.Key, log), o, log);
    }

    private static async Task GiveAsync(OwnSessionsFixture o, string kind = History, params ConfirmedKind[] kinds) =>
        (await o.Service.GiveAsync(kind, Shown(kinds: kinds), CancellationToken.None)).ShouldBe(ConsentChangeResult.Done);

    [Fact]
    public void Gate_NotGiven_FalseAndReadsNoFlags()
    {
        var (gate, o, _) = Arrange();
        o.Folders.Reading = Raised(ClaudeOtherOwner());

        gate.IsGiven(History).ShouldBeFalse();

        o.Folders.Reads.ShouldBe(0);
    }

    [Fact]
    public async Task Gate_GivenAndNoFlag_True()
    {
        var (gate, o, _) = Arrange();
        await GiveAsync(o);

        gate.IsGiven(History).ShouldBeTrue();
    }

    [Fact]
    public async Task Gate_FlagRaisedAndNotCovered_HistoryFalseNamesFollowInnerGate()
    {
        var (gate, o, _) = Arrange();
        await GiveAsync(o);
        await GiveAsync(o, Names);
        o.Folders.Reading = Raised(ClaudeOtherOwner());

        gate.IsGiven(History).ShouldBeFalse();
        gate.IsGiven(Names).ShouldBeTrue();
    }

    [Fact]
    public async Task Gate_FlagRaisedAndCovered_True()
    {
        var (gate, o, _) = Arrange();
        o.Folders.Reading = Raised(ClaudeOtherOwner());
        await GiveAsync(o, History, ClaudeKind());

        gate.IsGiven(History).ShouldBeTrue();
    }

    [Fact]
    public async Task Gate_NotConfirmable_False()
    {
        var (gate, o, _) = Arrange();
        o.Folders.Reading = Raised(ClaudeOtherOwner());
        await GiveAsync(o, History, ClaudeKind());
        o.Folders.Reading = Raised(ClaudeOtherOwner(path: null));

        gate.IsGiven(History).ShouldBeFalse();
    }

    [Fact]
    public async Task Gate_ReadingFails_False()
    {
        var (gate, o, _) = Arrange();
        await GiveAsync(o);
        o.Folders.Reading = new(new FolderFlags(false, false, false, false) { NeedsOwnSessionsConfirmation = true }, [], false);

        gate.IsGiven(History).ShouldBeFalse();
    }

    [Fact]
    public async Task Gate_UnexpectedException_Propagates()
    {
        var (gate, o, _) = Arrange();
        await GiveAsync(o);
        o.Folders.Throws = new FormatException("a defect");

        Should.Throw<FormatException>(() => gate.IsGiven(History));
    }

    [Fact]
    public async Task Gate_AgentNames_NeverReadsFlags()
    {
        var (gate, o, _) = Arrange();
        await GiveAsync(o);
        await GiveAsync(o, Names);
        o.Folders.Reading = Raised(ClaudeOtherOwner());
        var reads = o.Folders.Reads;

        gate.IsGiven(Names).ShouldBeTrue();

        o.Folders.Reads.ShouldBe(reads);
    }

    [Fact]
    public async Task Gate_PauseAndResume_LogOnceEachWithNoPath()
    {
        var (gate, o, log) = Arrange();
        await GiveAsync(o);
        o.Folders.Reading = Raised(ClaudeOtherOwner());

        gate.IsGiven(History);
        gate.IsGiven(History);
        log.Entries.Count.ShouldBe(1);
        await GiveAsync(o, History, ClaudeKind());
        gate.IsGiven(History).ShouldBeTrue();
        gate.IsGiven(History);

        log.Entries.Count.ShouldBe(2);
        log.Entries.Select(e => e.Level).ShouldBe([LogLevel.Warning, LogLevel.Information]);
        log.Entries.ShouldAllBe(e => !e.Message.Contains("Volume") && !e.Message.Contains("example-user") && e.Exception == null);
    }

    [Fact]
    public async Task Gate_ConcurrentCalls_LogEnterAndLeaveOnce()
    {
        var (gate, o, log) = Arrange();
        await GiveAsync(o);
        o.Folders.Reading = Raised(ClaudeOtherOwner());

        Parallel.For(0, 64, _ => gate.IsGiven(History));
        log.Entries.Count.ShouldBe(1);
        await GiveAsync(o, History, ClaudeKind());
        Parallel.For(0, 64, _ => gate.IsGiven(History));

        log.Entries.Count.ShouldBe(2);
    }
}
