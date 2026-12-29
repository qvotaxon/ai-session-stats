using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SessionInsights.Application.AiCalls;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.AiCalls;

namespace SessionInsights.Infrastructure.Tests;

/// <summary>The real gate, and by default the real policy, over the fake process runner of a test.</summary>
internal static class TestAiCalls
{
    public static IAiCallGate Gate(IProcessRunner processes, IAiCallPolicy? policy = null) => new AiCallGate(policy ?? Policy(), processes);

    public static AiCallPolicy Policy(
        IConsentGate? consents = null, IConsentService? states = null, IOwnSessionsStatus? ownSessions = null) =>
        new(
            consents ?? Substitute.For<IConsentGate>(),
            states ?? Substitute.For<IConsentService>(),
            ownSessions ?? Substitute.For<IOwnSessionsStatus>(),
            NullLogger<AiCallPolicy>.Instance);

    /// <summary>A policy that blocks every call, to see what a caller does with a block.</summary>
    public static IAiCallPolicy Blocking()
    {
        var policy = Substitute.For<IAiCallPolicy>();
        policy.Check(Arg.Any<string>(), Arg.Any<string?>())
            .Returns(new AiCallDecision(false, AiCallReasons.ConsentRequired, "test-only-kind"));
        return policy;
    }
}
