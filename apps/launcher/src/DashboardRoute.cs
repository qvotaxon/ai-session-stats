using System;

namespace SessionInsights.Open;

internal static class DashboardRoute
{
    public const int Port = 5180;
    public const string Host = "127.0.0.1";

    // The fixed route text for a link that LinkRule accepted, never the argument itself; null for anything else.
    public static string? FromLink(string link) => throw new NotImplementedException();
}
