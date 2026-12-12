using System;
using System.Text.RegularExpressions;

namespace SessionInsights.Open;

// The only link the launcher passes on: the exact prefix followed by a page the dashboard knows. The rules match
// scripts/open-session-insights.ps1 (which checks again): a raw string check, nothing decoded.
internal static class LinkRule
{
    public const string Prefix = "session-insights:open?page=";
    public const int MaxLength = 100;

    // The same text as the -cmatch in scripts/open-session-insights.ps1 (a test compares them). Names are
    // case-sensitive; the id is a GUID in canonical D form, hex in either case.
    public const string PagePattern =
        @"^(sessions|settings|changelog|session/[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\z";

    private static readonly Regex Page = new(PagePattern, RegexOptions.CultureInvariant);

    public static bool IsValid(string? link)
    {
        if (string.IsNullOrEmpty(link) || link.Length > MaxLength)
        {
            return false;
        }

        // A leading dash would be read by powershell.exe as one of its own switches.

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
