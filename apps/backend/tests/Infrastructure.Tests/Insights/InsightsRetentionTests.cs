using System;
using System.Globalization;
using SessionInsights.Infrastructure.Insights;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

public sealed class InsightsRetentionTests
{
    [Theory]
    [InlineData("2026-12-15", "2025-12-15")]
    [InlineData("2026-03-31", "2025-03-31")]
    [InlineData("2026-01-01", "2025-01-01")]
    [InlineData("2029-02-28", "2028-02-28")]
    [InlineData("2028-02-29", "2027-02-28")]
    [InlineData("2029-03-01", "2028-03-01")]
    public void Cutoff_IsTwelveMonthsBack_AlsoOverMonthEdgesAndLeapDays(string today, string expected) =>
        InsightsRetention.Cutoff(Day(today)).ShouldBe(Day(expected));

    private static DateOnly Day(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);
}
