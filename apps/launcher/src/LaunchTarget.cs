using System;

namespace SessionInsights.Open;

internal enum LaunchKind
{
    Nothing,
    Startup,
    Dashboard,
}

internal sealed record LaunchTarget(LaunchKind Kind, string? Url)
{
    // The pure decision table. readToken runs only when the dashboard address is built.
    public static LaunchTarget Build(
        ListenerState first,
        bool healthy,
        ListenerState recheck,
        Func<string?> readToken,
        string route,
        string ownFolder) => throw new NotImplementedException();
}
