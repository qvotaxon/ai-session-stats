using System;

namespace SessionInsights.Infrastructure.Snapshots;

/// <summary>The instant of a Clear (ADR-0008, "The Clear").</summary>
internal static class ClearInstant
{
    /// <summary>
    /// Rounds up to the next whole millisecond: the consent record keeps its times to the millisecond, and a truncated instant could
    /// lie before a batch's <c>builtAt</c> that was taken just earlier.
    /// </summary>
    public static DateTimeOffset CeilToMillisecond(DateTimeOffset instant)
    {
        var rest = instant.UtcTicks % TimeSpan.TicksPerMillisecond;
        return rest == 0 ? instant : instant.AddTicks(TimeSpan.TicksPerMillisecond - rest);
    }
}
