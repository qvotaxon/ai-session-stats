using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SessionInsights.Application.AiCalls;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Tests.Consent;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests;

/// <summary>A purpose that needs a consent of its own, so that the gate is tested apart from the real consent kinds (#873).</summary>
public sealed class TestOnlyConsentPurpose : IAiCallPurpose
{
    public const string Kind = "test-only-kind";

    public static string Name => "test-only";

    public static string? RequiredConsent => Kind;
}

public sealed class AiCallGateTests
{
    private static readonly ProcessSpec Spec = new("cli", ["-p"], "folder", StandardInput: "text");

    private readonly IProcessRunner processes = Substitute.For<IProcessRunner>();
    private readonly IConsentGate consents = Substitute.For<IConsentGate>();
    private readonly IConsentService states = Substitute.For<IConsentService>();
    private readonly IOwnSessionsStatus ownSessions = Substitute.For<IOwnSessionsStatus>();

    private IAiCallGate Gate() => TestAiCalls.Gate(processes, TestAiCalls.Policy(consents, states, ownSessions));

    [Fact]
    public void All_ListsEveryPurposeWithTheConsentItNeeds()
    {
        AiCallPurposes.All.ShouldBe(
        [
            new AiCallPurposeInfo("session-report", null),
            new AiCallPurposeInfo("skill-analysis", null),
            new AiCallPurposeInfo("session-classification", "ai-prompt-analysis"),
        ]);
        typeof(IAiCallPurpose).Assembly.GetTypes()
            .Count(t => !t.IsInterface && typeof(IAiCallPurpose).IsAssignableFrom(t))
            .ShouldBe(AiCallPurposes.All.Count);
    }

    [Fact]
    public async Task RunAsync_ForAPurposeWithoutConsent_PassesTheSpecOnAndReadsNoConsent()
    {
        var expected = new ProcessResult(3, "out", "err");
        using var cancellation = new CancellationTokenSource();
        processes.RunAsync(Spec, cancellation.Token).Returns(expected);

        var call = await Gate().RunAsync<SessionReportPurpose>(Spec, cancellation.Token);

        call.Decision.ShouldBe(new AiCallDecision(true));
        call.Process.ShouldBeSameAs(expected);
        consents.ReceivedCalls().ShouldBeEmpty();
        states.ReceivedCalls().ShouldBeEmpty();
        ownSessions.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task RunAsync_ProcessThrows_PassesTheExceptionThrough()
    {
        var failure = new IOException("gone");
        processes.RunAsync(Spec, Arg.Any<CancellationToken>()).ThrowsAsync(failure);

        var thrown = await Should.ThrowAsync<IOException>(() => Gate().RunAsync<SessionReportPurpose>(Spec, TestContext.Current.CancellationToken));

        thrown.ShouldBeSameAs(failure);
    }

    [Fact]
    public async Task RunAsync_ConsentGiven_StartsTheProcess()
    {
        consents.IsGiven(TestOnlyConsentPurpose.Kind).Returns(true);
        processes.RunAsync(Spec, Arg.Any<CancellationToken>()).Returns(new ProcessResult(0, "", ""));

        var call = await Gate().RunAsync<TestOnlyConsentPurpose>(Spec, TestContext.Current.CancellationToken);

        call.Decision.Allowed.ShouldBeTrue();
        call.Process.ShouldNotBeNull();
    }

    [Theory]
    [InlineData(ConsentState.NotAsked, false, false, AiCallReasons.ConsentRequired)]
    [InlineData(ConsentState.Declined, false, false, AiCallReasons.ConsentRequired)]
    [InlineData(ConsentState.Withdrawn, false, false, AiCallReasons.ConsentRequired)]
    [InlineData(ConsentState.NewTextPending, false, false, AiCallReasons.ConsentRequired)]
    [InlineData(ConsentState.NewTextDeclined, false, false, AiCallReasons.ConsentRequired)]
    [InlineData(ConsentState.RecordMissing, false, false, AiCallReasons.ConsentRequired)]
    [InlineData(ConsentState.RecordUnreadable, false, false, AiCallReasons.ConsentCheckFailed)]
    [InlineData(ConsentState.Given, true, false, AiCallReasons.OwnSessionsNotConfirmed)]
    [InlineData(ConsentState.Given, true, true, AiCallReasons.ConsentCheckFailed)]
    [InlineData(ConsentState.Given, false, false, AiCallReasons.ConsentCheckFailed)]
    public async Task RunAsync_ConsentNotGiven_BlocksWithAReasonAndStartsNothing(
        ConsentState state, bool flagRaised, bool covered, string reason)
    {
        states.StateOf(TestOnlyConsentPurpose.Kind).Returns(state);
        ownSessions.Read().Returns(new OwnSessionsStatus(flagRaised, true, covered, []));

        var call = await Gate().RunAsync<TestOnlyConsentPurpose>(Spec, TestContext.Current.CancellationToken);

        call.Decision.ShouldBe(new AiCallDecision(false, reason, TestOnlyConsentPurpose.Kind));
        call.Process.ShouldBeNull();
        processes.ReceivedCalls().ShouldBeEmpty();
    }

    // A raised folder flag closes the analysis kinds also when the usage-history confirmation covers it (#874).
    [Theory]
    [InlineData(true, true, AiCallReasons.OwnSessionsNotConfirmed)]
    [InlineData(true, false, AiCallReasons.OwnSessionsNotConfirmed)]
    [InlineData(false, false, AiCallReasons.ConsentCheckFailed)]
    public void Check_AnalysisConsentGivenButClosed_SaysWhy(bool flagRaised, bool covered, string reason)
    {
        states.StateOf("ai-prompt-analysis").Returns(ConsentState.Given);
        ownSessions.Read().Returns(new OwnSessionsStatus(flagRaised, true, covered, []));

        Gate().Check<SessionClassificationPurpose>().ShouldBe(new AiCallDecision(false, reason, "ai-prompt-analysis"));
    }

    [Fact]
    public async Task RunAsync_CheckThrows_BlocksAndStartsNothing()
    {
        consents.IsGiven(TestOnlyConsentPurpose.Kind).Returns(_ => throw new InvalidOperationException("broken"));

        var call = await Gate().RunAsync<TestOnlyConsentPurpose>(Spec, TestContext.Current.CancellationToken);

        call.Decision.ShouldBe(new AiCallDecision(false, AiCallReasons.ConsentCheckFailed, TestOnlyConsentPurpose.Kind));
        processes.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public void Check_ReadsTheConsentAgainOnEveryCall()
    {
        consents.IsGiven(TestOnlyConsentPurpose.Kind).Returns(true, false);
        var gate = Gate();

        gate.Check<TestOnlyConsentPurpose>().Allowed.ShouldBeTrue();
        gate.Check<TestOnlyConsentPurpose>().Allowed.ShouldBeFalse();
    }

    [Fact]
    public void Check_WithAnUnreadableConsentFile_BlocksOnlyThePurposeThatNeedsAConsent()
    {
        var fixture = new ConsentFixture();
        fixture.WriteRoot("consents.json", "{not json");
        var gate = TestAiCalls.Gate(processes, TestAiCalls.Policy(fixture.Gate, fixture.Service, ownSessions));
        // The test kind must be in the catalogue, or the state reads "not asked" without opening the file.
        fixture.Versions[TestOnlyConsentPurpose.Kind] = 1;

        gate.Check<SessionReportPurpose>().Allowed.ShouldBeTrue();
        gate.Check<SkillAnalysisPurpose>().Allowed.ShouldBeTrue();
        gate.Check<TestOnlyConsentPurpose>().Reason.ShouldBe(AiCallReasons.ConsentCheckFailed);
    }
}
