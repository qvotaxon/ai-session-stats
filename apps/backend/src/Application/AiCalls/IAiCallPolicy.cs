namespace SessionInsights.Application.AiCalls;

/// <summary>Decides whether an AI call may start. It never starts a process.</summary>
public interface IAiCallPolicy
{
    AiCallDecision Check(string purpose, string? requiredConsent);
}
