using System.Collections.Generic;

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

/// <summary>Name and needed consent of one purpose.</summary>
public sealed record AiCallPurposeInfo(string Name, string? RequiredConsent);

public static class AiCallPurposes
{
    public static IReadOnlyList<AiCallPurposeInfo> All { get; } = [Of<SessionReportPurpose>(), Of<SkillAnalysisPurpose>()];

    private static AiCallPurposeInfo Of<TPurpose>()
        where TPurpose : IAiCallPurpose => new(TPurpose.Name, TPurpose.RequiredConsent);
}
