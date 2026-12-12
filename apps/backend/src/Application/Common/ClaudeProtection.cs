using System.Collections.Generic;

namespace SessionInsights.Application.Common;

public static class ClaudeProtectionState
{
    public const string Enabled = "enabled";
    public const string Partial = "partial";
    public const string Disabled = "disabled";
    public const string Unavailable = "unavailable";
}

/// <summary>
/// The opt-in "protect Claude Code settings" state. <paramref name="Rules"/> are the exact deny rules the opt-in adds,
/// so the dashboard can show them before anything is written; they are empty when the state is unavailable.
/// </summary>
public sealed record ClaudeProtectionDto(string State, string? Reason, IReadOnlyList<string> Rules);

public interface IClaudeProtection
{
    ClaudeProtectionDto Get();

    /// <summary>Adds the deny rules to the user's own Claude Code settings. Takes no input: the rules always come from the install layout and the resolved settings path.</summary>
    ClaudeProtectionDto Enable();

    /// <summary>Removes exactly the rules <see cref="Enable"/> adds and leaves everything else in the file.</summary>
    ClaudeProtectionDto Disable();
}
