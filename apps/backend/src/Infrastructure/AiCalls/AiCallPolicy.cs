using System;
using Microsoft.Extensions.Logging;
using SessionInsights.Application.AiCalls;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Infrastructure.AiCalls;

/// <summary>Reads the consent layer for one AI call. It never starts a process (ADR-0033).</summary>
internal sealed class AiCallPolicy(
    IConsentGate consents,
    IConsentService states,
    IOwnSessionsStatus ownSessions,
    ILogger<AiCallPolicy> logger) : IAiCallPolicy
{
    public AiCallDecision Check(string purpose, string? requiredConsent)
    {
        // Before anything is read: reports and Evolve must run also when consents.json cannot be read.
        if (requiredConsent is null)
        {
            return new AiCallDecision(true);
        }

        string reason;
        try
        {
            if (consents.IsGiven(requiredConsent))
            {
                return new AiCallDecision(true);
            }

            reason = ReasonFor(requiredConsent);
        }
        // Every failure blocks the call (#873, "a check that fails blocks the call"), so no narrower list: an exception type nobody
        // foresaw must not decide this. Cancellation is not a failed check.
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Type only: a file exception names the file path, which holds the user name (ADR-0008).
            logger.LogWarning("Could not check a consent for an AI call ({ExceptionType})", ex.GetType().Name);
            reason = AiCallReasons.ConsentCheckFailed;
        }

        logger.LogInformation("AI call blocked: Purpose={Purpose} Reason={Reason}", purpose, reason);
        return new AiCallDecision(false, reason, requiredConsent);
    }

    // IsGiven said no. The state only picks the reason; it never allows a call.
    private string ReasonFor(string kind)
    {
        var state = states.StateOf(kind);
        if (state == ConsentState.RecordUnreadable)
        {
            return AiCallReasons.ConsentCheckFailed;
        }

        if (state != ConsentState.Given)
        {
            return AiCallReasons.ConsentRequired;
        }

        var status = ownSessions.Read();
        // The confirmation of usage-history does not count for the analysis kinds (#872): any raised flag closes them.
        return status.FlagRaised && (!status.CoveredByLatestGive || AnalysisConsentKinds.Contains(kind))
            ? AiCallReasons.OwnSessionsNotConfirmed
            : AiCallReasons.ConsentCheckFailed;
    }
}
