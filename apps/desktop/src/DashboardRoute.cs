using System;

namespace SessionInsights.Desktop;

public static class DashboardRoute
{
    public const int Port = 5180;
    public const string Host = "127.0.0.1";

    private const string SessionPagePrefix = "session/";

    // The fixed route text for a link that LinkRule accepted, never the argument itself; null for anything else.
    public static string? FromLink(string link)
    {
        if (!LinkRule.IsValid(link))
        {
            return null;
        }

        var page = link[LinkRule.Prefix.Length..];
        return page switch
        {
            "sessions" => "sessions",
            "settings" => "settings",
            "changelog" => "changelog",
            _ when page.StartsWith(SessionPagePrefix, StringComparison.Ordinal) => "sessions/" + page[SessionPagePrefix.Length..],
            _ => null,
        };
    }
}
