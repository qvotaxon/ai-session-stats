using System;

namespace SessionInsights.Domain.Sessions;

public enum LiveState
{
    Working,
    WaitingOnUser,
    UserTurn,
}

public static class LiveStates
{
    /// <summary>The state of a session at <paramref name="now"/>, or null when it is not live.</summary>
    public static LiveState? Of(LiveSignal signal, DateTimeOffset now)
    {
        // The first line that fits decides (docs/metrics.md, "Where a session's time went").
        if (signal.LastActivityAt is not { } last || now - last > ActivityLimits.LiveFor || signal.ShutDown)
        {
            return null;
        }

        if (signal.QuestionOpen)
        {
            return LiveState.WaitingOnUser;
        }

        var subagentRuns = signal.SubagentCallOpen
            || (signal.LastSubagentActivityAt is { } subagent && now - subagent <= ActivityLimits.Gap);
        return signal.MainWorking || subagentRuns ? LiveState.Working : LiveState.UserTurn;
    }
}
