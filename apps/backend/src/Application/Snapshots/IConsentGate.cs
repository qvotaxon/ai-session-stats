namespace SessionInsights.Application.Snapshots;

/// <summary>The stable names of the consent kinds (ADR-0021, amendment of 2026-12-19, decision 11). #69 uses the first two only.</summary>
public static class ConsentKinds
{
    public const string UsageHistory = "usage-history";
    public const string AgentNames = "agent-names";
}

/// <summary>
/// Answers whether a consent kind is currently given. Anything that stores usage history asks it first. While <c>usage-history</c> is
/// given but a source folder flag is raised and not covered by the latest confirmation, it answers false for <c>usage-history</c>
/// (issue #657): storing pauses, nothing is deleted, and <c>agent-names</c> follows the consent state alone. The four analysis kinds
/// (<c>AnalysisConsentKinds</c>, issue #874) have no confirmation of their own yet, so it answers false for them on any raised flag.
/// </summary>
public interface IConsentGate
{
    bool IsGiven(string consentKind);
}

/// <summary>The default gate: nothing is granted, so nothing is written.</summary>
public sealed class NoConsentGate : IConsentGate
{
    public bool IsGiven(string consentKind) => false;
}
