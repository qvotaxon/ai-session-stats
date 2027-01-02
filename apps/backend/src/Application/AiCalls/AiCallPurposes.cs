using System.Collections.Generic;
using SessionInsights.Application.Insights;

namespace SessionInsights.Application.AiCalls;

/// <summary>A report on one session, started by the user.</summary>
public sealed class SessionReportPurpose : IAiCallPurpose
{
    public static string Name => "session-report";

    public static string? RequiredConsent => null;
}

/// <summary>The Evolve analysis of the user's own requests, started by the user.</summary>
public sealed class SkillAnalysisPurpose : IAiCallPurpose
{
    public static string Name => "skill-analysis";

    public static string? RequiredConsent => null;
}

/// <summary>
/// The classification of the user's own prompts (#259). It stands for the analyses the consent text names, not for background work in
/// general.
/// </summary>
public sealed class SessionClassificationPurpose : IAiCallPurpose
{
    public static string Name => "session-classification";

    public static string? RequiredConsent => AnalysisConsentKinds.AiPromptAnalysis;
}

/// <summary>Name and needed consent of one purpose.</summary>
public sealed record AiCallPurposeInfo(string Name, string? RequiredConsent);

public static class AiCallPurposes
{
    public static IReadOnlyList<AiCallPurposeInfo> All { get; } =
        [Of<SessionReportPurpose>(), Of<SkillAnalysisPurpose>(), Of<SessionClassificationPurpose>()];

    private static AiCallPurposeInfo Of<TPurpose>()
        where TPurpose : IAiCallPurpose => new(TPurpose.Name, TPurpose.RequiredConsent);
}
