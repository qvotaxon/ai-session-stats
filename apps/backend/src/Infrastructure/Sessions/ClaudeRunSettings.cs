namespace SessionInsights.Infrastructure.Sessions;

/// <summary>
/// The inline settings every Claude run the app starts itself (reports and Evolve) passes with <c>--settings</c>.
/// One place, so the callers cannot drift.
/// </summary>
internal static class ClaudeRunSettings
{
    public const string Json = """{"disableAllHooks":true,"cleanupPeriodDays":36500}""";
}
