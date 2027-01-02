using System;

namespace SessionInsights.Application.Insights;

/// <summary>The rules of an effort rating that need no storage (#629). Every date is a local date of one time zone.</summary>
public static class EffortRatingRules
{
    /// <summary>
    /// Why a session of <paramref name="day"/> cannot be rated on <paramref name="ratedOn"/>, or null. <paramref name="cutoff"/> is
    /// the first day that retention still keeps.
    /// </summary>
    public static InsightsRefusal? Refusal(DateOnly day, DateOnly ratedOn, DateOnly cutoff) =>
        day > ratedOn ? InsightsRefusal.DayInFuture
        : day < cutoff ? InsightsRefusal.DayPastRetention
        : null;

    /// <summary>The ISO week, Monday to Sunday, in which a rating of a session of <paramref name="day"/> counts.</summary>
    public static InsightsDayRange Week(DateOnly day)
    {
        var monday = day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
        return new(monday, monday.AddDays(6));
    }
}
