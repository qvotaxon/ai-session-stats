using System;

namespace SessionInsights.Open;

// The registered command is exactly "<own path>" "%1". The process's own raw command line is checked in that exact
// form, so what the parsed argument array hides (a second argument, a quote inside the argument, a different path)
// is refused too.
internal static class RawCommandLine
{
    public static bool TryGetLink(string? rawCommandLine, string ownPath, out string link)
    {
        link = string.Empty;
        if (string.IsNullOrEmpty(rawCommandLine) || string.IsNullOrEmpty(ownPath))
        {
            return false;
        }

        // Only spaces after the last quote are ignored (some launchers leave one); nothing else is, anywhere.
        var line = rawCommandLine.TrimEnd(' ');
        var head = "\"" + ownPath + "\" \"";
        if (!line.StartsWith(head, StringComparison.OrdinalIgnoreCase)
            || line.Length <= head.Length + 1
            || line[^1] != '"')
        {
            return false;
        }

        var candidate = line.Substring(head.Length, line.Length - head.Length - 1);
        if (candidate.Contains('"'))
        {
            return false;
        }

        link = candidate;
        return true;
    }
}
