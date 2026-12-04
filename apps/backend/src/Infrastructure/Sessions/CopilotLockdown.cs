using System;
using System.Globalization;
using System.Text;

namespace SessionInsights.Infrastructure.Sessions;

/// <summary>
/// The Copilot CLI lockdown shared by every run that feeds it untrusted input (Evolve, and Copilot reports): the
/// constant arguments, the inherited variables to remove, and the escape for '@'. One place, so the callers cannot drift.
/// </summary>
internal static class CopilotLockdown
{
    // The six characters backslash, u, 0, 0, 4, 0: the JSON escape for '@'. Built from two parts, never typed as one
    // literal: an editor or tool may decode such a literal back to '@' without any warning.
    private const string EscapedAt = "\\" + "u0040";

    // The two characters backslash and u that start every JSON unicode escape, built from parts for the same reason.
    private const string UnicodeEscapePrefix = "\\" + "u";

    private const char MaxAscii = '\u007f';

    // No -p: with -p the CLI ignores stdin and a multi-line argument is cut at the first newline (#99).
    public static string[] Arguments { get; } =
    [
        "--silent", "--no-custom-instructions", "--disable-builtin-mcps",
        "--disable-mcp-server", "computer-use", "--no-ask-user",
        "--available-tools=view", "--sync-session=off", "--disallow-temp-dir",
        "--deny-tool", "shell", "--deny-tool", "write", "--deny-tool", "read",
        "--deny-tool", "url", "--deny-tool", "memory",
    ];

    // Inherited variables that would widen the permission, tool, instruction, hook, MCP, autonomy or egress
    // surface, or change which session the child resumes. Auth, host, home, model and provider variables stay.
    public static string[] RemovedEnvironment { get; } =
    [
        "COPILOT_ALLOW_ALL", "COPILOT_ASSISTED_APPROVAL", "COPILOT_PLAN_THEN_AUTOPILOT",
        "GITHUB_COPILOT_PROMPT_MODE_EXTENSIONS", "GITHUB_COPILOT_PROMPT_MODE_REPO_HOOKS",
        "GITHUB_COPILOT_PROMPT_MODE_WORKSPACE_MCP", "COPILOT_SKILLS_DIRS", "COPILOT_CUSTOM_INSTRUCTIONS_DIRS",
        "COPILOT_OTEL_ENABLED", "COPILOT_OTEL_FILE_EXPORTER_PATH", "OTEL_EXPORTER_OTLP_ENDPOINT",
        "COPILOT_ENABLE_INTERRUPTED_SESSION_RESTORE",
    ];

    /// <summary>The Copilot CLI turns "@path" in piped input into a file attachment, so escape it (same JSON meaning).</summary>
    public static string EscapeAt(string text) => text.Replace("@", EscapedAt, StringComparison.Ordinal);

    /// <summary>
    /// For serialised JSON headed for the CLI's stdin: every '@' and every UTF-16 code unit above U+007F becomes a JSON
    /// escape (same meaning), so the text is pure ASCII. The CLI folds look-alike characters (such as a fullwidth at sign)
    /// before it parses "@path", so only plain ASCII is safe. Other ASCII characters stay as they are.
    /// </summary>
    public static string EscapeForCli(string json)
    {
        var escaped = new StringBuilder(json.Length);
        foreach (var character in json)
        {
            if (character == '@')
            {
                escaped.Append(EscapedAt);
            }
            else if (character > MaxAscii)
            {
                escaped.Append(UnicodeEscapePrefix).Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
            }
            else
            {
                escaped.Append(character);
            }
        }

        return escaped.ToString();
    }
}
