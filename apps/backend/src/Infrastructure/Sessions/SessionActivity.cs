using System;

namespace SessionInsights.Infrastructure.Sessions;

/// <summary>What the transcript readers and the usage history writer count as a session that is still being written.</summary>
internal static class SessionActivity
{
    /// <summary>A transcript file written more recently than this is still being written: its session has no end yet and its rows are incomplete.</summary>
    public static readonly TimeSpan ActiveWindow = TimeSpan.FromMinutes(5);
}
