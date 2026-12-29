using System;
using System.Collections.Generic;
using System.Linq;

namespace SessionInsights.Domain.Sessions;

/// <summary>Parallel tasks (b) of docs/metrics.md.</summary>
public static class ParallelWork
{
    /// <summary>
    /// The number of different other sessions of the same source with an activity window that overlaps one of this session's;
    /// windows that touch count. Null when this session has no window.
    /// </summary>
    public static int? OtherActiveSessions(Session session, IReadOnlyList<Session> all)
    {
        var windows = session.Timing.Windows;
        return windows.Count == 0
            ? null
            : all.Count(other => other.Source == session.Source
                && !string.Equals(other.Id, session.Id, StringComparison.OrdinalIgnoreCase)
                && Overlap(windows, other.Timing.Windows));
    }

    // Both lists are sorted and do not overlap themselves.
    private static bool Overlap(IReadOnlyList<ActivityWindow> first, IReadOnlyList<ActivityWindow> second)
    {
        for (int i = 0, j = 0; i < first.Count && j < second.Count;)
        {
            if (first[i].End < second[j].Start)
            {
                i++;
            }
            else if (second[j].End < first[i].Start)
            {
                j++;
            }
            else
            {
                return true;
            }
        }

        return false;
    }
}
