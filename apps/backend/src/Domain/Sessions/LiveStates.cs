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
    public static LiveState? Of(LiveSignal signal, DateTimeOffset now) => null;
}
