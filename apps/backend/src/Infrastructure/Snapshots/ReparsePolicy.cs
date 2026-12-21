using System;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Infrastructure.Snapshots;

/// <summary>
/// What the writer remembers in memory about the last parse of one session (never stored).
/// </summary>
/// <param name="Signature">The <c>SessionFileGroup.Signature</c> at that parse.</param>
/// <param name="LastReadIncomplete">The read was incomplete: a malformed line, or a file written within the active window.</param>
/// <param name="Hold">The reason the store held the session at that parse, or null when it was written.</param>
/// <param name="ParsedAfterWindow">The parse happened when the latest file write was already older than the active window.</param>
internal sealed record ParsedEntry(string Signature, bool LastReadIncomplete, HoldReason? Hold, bool ParsedAfterWindow);

/// <summary>
/// Decides whether the writer parses a session again (issue #551, "Re-parse rules"): a session it has not parsed since start, or whose
/// signature changed, is parsed. A session held as <c>IncompleteWouldLower</c>, <c>NotContinuation</c> or <c>NamesKept</c>, or whose
/// last read was incomplete, is parsed once more on the first pass after the active window, with the signature unchanged. A session
/// held as <c>FileMissing</c> is parsed again only when its signature changes.
/// </summary>
internal static class ReparsePolicy
{
    public static bool ShouldParse(ParsedEntry? entry, string signature, DateTimeOffset latestFileWrite, DateTimeOffset now, TimeSpan window)
    {
        if (entry is null || !string.Equals(entry.Signature, signature, StringComparison.Ordinal))
        {
            return true;
        }

        var worthAnotherTry = entry.LastReadIncomplete
            || entry.Hold is HoldReason.IncompleteWouldLower or HoldReason.NotContinuation or HoldReason.NamesKept;
        return worthAnotherTry && !entry.ParsedAfterWindow && !IsInsideWindow(latestFileWrite, now, window);
    }

    /// <summary>Whether a parse at <paramref name="now"/> still sees the session as being written.</summary>
    public static bool IsInsideWindow(DateTimeOffset latestFileWrite, DateTimeOffset now, TimeSpan window) =>
        now - latestFileWrite < window;
}
