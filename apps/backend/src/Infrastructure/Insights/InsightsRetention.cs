using System;

namespace SessionInsights.Infrastructure.Insights;

/// <summary>The fixed retention of the insights kinds (ADR-0021, amendment of #619, decision 6): 12 months by the local day.</summary>
internal static class InsightsRetention
{
    public const int Months = 12;

    /// <summary>The first day that is still kept on <paramref name="today"/>; a day before it is past retention.</summary>
    public static DateOnly Cutoff(DateOnly today) => today.AddMonths(-Months);
}
