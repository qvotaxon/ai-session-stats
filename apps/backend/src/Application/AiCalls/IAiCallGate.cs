using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Common;

namespace SessionInsights.Application.AiCalls;

/// <summary>The only way to start a process that calls an AI model (ADR-0033).</summary>
public interface IAiCallGate
{
    /// <summary>The check on its own, for a caller that writes something before the start: a blocked call leaves no trace.</summary>
    AiCallDecision Check<TPurpose>()
        where TPurpose : IAiCallPurpose;

    /// <summary>
    /// Checks and then starts the process. A blocked call is a result with a reason, not an exception. Exceptions and cancellation of
    /// the process pass through unchanged.
    /// </summary>
    Task<AiCallResult> RunAsync<TPurpose>(ProcessSpec spec, CancellationToken cancellationToken)
        where TPurpose : IAiCallPurpose;
}
