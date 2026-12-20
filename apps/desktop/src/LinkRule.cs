using System;
using System.Text.RegularExpressions;

namespace SessionInsights.Desktop;

// The only link the launcher acts on: the exact prefix followed by a page the dashboard knows. A raw string check,
// nothing decoded.
public static class LinkRule
{
    public const string Prefix = "session-insights:open?page=";
    public const int MaxLength = 100;

    // The same text as the -cmatch in scripts/tray.ps1 and scripts/start-session-insights.ps1 (a test compares them).
    // Names are case-sensitive; the id is a GUID in canonical D form, hex in either case.
    public const string PagePattern =
        @"^(sessions|settings|changelog|session/[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\z";

    private static readonly Regex Page = new(PagePattern, RegexOptions.CultureInvariant);

    public static bool IsValid(string? link)
    {
        if (string.IsNullOrEmpty(link) || link.Length > MaxLength)
        {
            return false;
        }

        foreach (var character in link)
        {
            if (character is '%' or '"' or '\\' || char.IsWhiteSpace(character) || char.IsControl(character))
            {
                return false;
            }
        }

        if (!link.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        return Page.IsMatch(link.AsSpan(Prefix.Length));
    }
}
