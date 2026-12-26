namespace SessionInsights.Infrastructure.Sessions;

/// <summary>
/// The inline settings every Claude run the app starts itself (reports and Evolve) passes with <c>--settings</c>.
/// One place, so the callers cannot drift.
/// </summary>
internal static class ClaudeRunSettings
{
    public const string Json = """{"disableAllHooks":true,"cleanupPeriodDays":36500}""";

    /// <summary>For Evolve: also switches attachment handling off for the run.</summary>
    public const string AnalysisJson = """{"disableAllHooks":true,"cleanupPeriodDays":36500,"env":{"CLAUDE_CODE_DISABLE_ATTACHMENTS":"1"}}""";
}
