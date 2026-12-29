using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.AiCalls;
using SessionInsights.Application.Common;

namespace SessionInsights.Infrastructure.AiCalls;

/// <summary>Starts AI processes. It names the process runner and the policy, and no consent type (ADR-0033).</summary>
internal sealed class AiCallGate(IAiCallPolicy policy, IProcessRunner processes) : IAiCallGate
{
    public AiCallDecision Check<TPurpose>()
        where TPurpose : IAiCallPurpose => policy.Check(TPurpose.Name, TPurpose.RequiredConsent);

    public async Task<AiCallResult> RunAsync<TPurpose>(ProcessSpec spec, CancellationToken cancellationToken)
        where TPurpose : IAiCallPurpose
    {
        // Directly before the start, on every call, without a cache: a consent switched off works on the next call.
        var decision = policy.Check(TPurpose.Name, TPurpose.RequiredConsent);
        return decision.Allowed
            ? new AiCallResult(decision, await processes.RunAsync(spec, cancellationToken))
            : new AiCallResult(decision, null);
    }
}
