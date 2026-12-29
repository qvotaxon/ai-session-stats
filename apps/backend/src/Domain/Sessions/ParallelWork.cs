using System.Collections.Generic;

namespace SessionInsights.Domain.Sessions;

/// <summary>Parallel tasks (b) of docs/metrics.md.</summary>
public static class ParallelWork
{
    /// <summary>
    /// The number of different other sessions of the same source with an activity window that overlaps one of this session's;
    /// windows that touch count. Null when this session has no window.
    /// </summary>
    public static int? OtherActiveSessions(Session session, IReadOnlyList<Session> all) => null;
}
