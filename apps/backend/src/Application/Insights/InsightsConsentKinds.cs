namespace SessionInsights.Application.Insights;

/// <summary>
/// The stable names of the three developer-insights consent kinds (ADR-0021, amendment of 2026-12-19, decision 11). They sit apart
/// from <c>ConsentKinds</c>, which belongs to the usage-history work; the consent catalogue that gives these kinds a text uses them.
/// </summary>
public static class InsightsConsentKinds
{
    public const string PromptRecords = "prompt-records";

    public const string EffortRatings = "effort-ratings";

    public const string BuildTestOutcomes = "build-test-outcomes";
}
