using System;
using System.Collections.Generic;
using System.Linq;
using SessionInsights.Domain.Sessions;

namespace SessionInsights.Infrastructure.Sessions;

/// <summary>A user prompt, or the start of a report turn, as a reader came across it.</summary>
/// <param name="SortAt">The time used for the order: the entry's own, else that of the row before it.</param>
internal sealed class PromptEntry(DateTimeOffset? sortAt, string? id, DateTimeOffset? at, bool sentWhileWorking, bool isReport)
{
    public DateTimeOffset? SortAt { get; } = sortAt;

    public string? Id { get; } = id;

    public DateTimeOffset? At { get; } = at;

    public bool SentWhileWorking { get; } = sentWhileWorking;

    public bool IsReport { get; } = isReport;

    public long? ContextTokens { get; set; }

    public bool ContextFromFallback { get; set; }

    public int? PermissionWaits { get; set; }
}

/// <summary>Orders the prompts of a session and gives each the end of the turn before it, the same for every CLI (#254).</summary>
internal static class PromptTimeline
{
    /// <param name="entries">Prompts and report turns, in read order.</param>
    /// <param name="turnEnds">Every moment at which the main agent ended a turn.</param>
    public static IReadOnlyList<SessionPrompt> Build(IReadOnlyList<PromptEntry> entries, IReadOnlyList<DateTimeOffset> turnEnds)
    {
        var ends = turnEnds.Order().ToArray();
        var prompts = new List<SessionPrompt>();
        PromptEntry? previous = null;
        var reportSince = false;

        // OrderBy is stable, so entries of the same time keep their read order.
        foreach (var entry in entries.OrderBy(e => e.SortAt ?? DateTimeOffset.MinValue))
        {
            if (entry.IsReport)
            {
                reportSince = true;
                continue;
            }

            var ended = reportSince ? null : LastBetween(ends, previous?.At, entry.At);
            prompts.Add(new SessionPrompt(entry.Id, prompts.Count, entry.At, entry.ContextTokens, entry.ContextFromFallback, ended, entry.SentWhileWorking)
            {
                PermissionWaits = entry.PermissionWaits,
            });
            previous = entry;
            reportSince = false;
        }

        return prompts;
    }

    // The last end after the previous prompt and not after this one; null when either time is unknown.
    private static DateTimeOffset? LastBetween(DateTimeOffset[] ends, DateTimeOffset? after, DateTimeOffset? upTo)
    {
        if (after is not { } from || upTo is not { } to)
        {
            return null;
        }

        var found = Array.BinarySearch(ends, to);
        var index = found >= 0 ? found : ~found - 1;
        return index >= 0 && ends[index] > from ? ends[index] : null;
    }
}
