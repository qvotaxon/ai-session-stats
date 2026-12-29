using System;
using SessionInsights.Application.Insights;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.Insights;

public sealed class EffortRatingRulesTests
{
    private static readonly DateOnly RatedOn = new(2026, 12, 29);
    private static readonly DateOnly Cutoff = new(2025, 12, 29);

    [Theory]
    [InlineData("2026-12-30", "day_in_future")]
    [InlineData("2026-12-29", null)]
    [InlineData("2025-12-29", null)]
    [InlineData("2025-12-28", "day_past_retention")]
    public void Refusal_Day_IsRefusedOutsideRetentionAndInTheFuture(string day, string? reason) =>
        (EffortRatingRules.Refusal(DateOnly.Parse(day, null), RatedOn, Cutoff)?.Reason).ShouldBe(reason);

    [Theory]
    [InlineData("2026-12-25", "2026-12-21")] // a Friday, rated on the Monday after, counts in its own week
    [InlineData("2026-12-21", "2026-12-21")]
    [InlineData("2026-12-27", "2026-12-21")]
    [InlineData("2027-01-01", "2026-12-28")]
    public void Week_OfTheSessionDay_RunsFromMondayToSunday(string day, string monday)
    {
        var from = DateOnly.Parse(monday, null);

        EffortRatingRules.Week(DateOnly.Parse(day, null)).ShouldBe(new InsightsDayRange(from, from.AddDays(6)));
    }
}
