using System;
using System.IO;
using System.IO.Abstractions;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;

namespace SessionInsights.Infrastructure.Claude;

public sealed class ClaudeStatusLineChecker(
    IFileSystem fs,
    IOptions<SessionInsightsOptions> options,
    IInstallLayout layout,
    StatusLineExpectation expectation) : IClaudeStatusLineChecker
{
    public const string ScriptName = "claude-statusline.ps1";

    public ClaudeStatusLineCheckDto Check()
    {
        // Nothing is read for a copy that is not installed: a source run has no verified script and no statusLine to point at it.
        if (!layout.IsInstalled)
        {
            return new(StatusLineStatus.NotInstalled, "This check is for installed copies only.");
        }

        if (!ScriptMatches())
        {
            return new(StatusLineStatus.ScriptChanged,
                "The installed status line script is missing, unreadable or differs from the one that shipped with this version. Reinstall or update Session Insights to restore it.");
        }

        return CheckSettings();
    }

    /// <summary>The command the README documents. Compared exactly (ignoring only letter case, as Windows does for paths): a command that merely contains the path would also pass one that runs something else after it.</summary>
    private string ExpectedCommand() =>
        $"powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"{fs.Path.Combine(layout.AppPath, ScriptName)}\"";

    private bool ScriptMatches()
    {
        try
        {
            var hash = Convert.ToHexString(SHA256.HashData(fs.File.ReadAllBytes(fs.Path.Combine(layout.AppPath, ScriptName))));
            return string.Equals(hash, expectation.ScriptSha256, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private ClaudeStatusLineCheckDto CheckSettings()
    {
        var settingsPath = fs.Path.Combine(options.Value.ResolveClaudeConfigDir(), "settings.json");
        string text;
        try
        {
            if (!fs.File.Exists(settingsPath))
            {
                return Missing();
            }

            text = fs.File.ReadAllText(settingsPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Unreadable();
        }

        try
        {
            // Strict parse: no comments, no trailing commas. Only the statusLine key is looked at.
            using var document = JsonDocument.Parse(text);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return Unreadable();
            }

            if (!document.RootElement.TryGetProperty("statusLine", out var statusLine) || statusLine.ValueKind == JsonValueKind.Null)
            {
                return Missing();
            }

            return IsExpected(statusLine) ? new(StatusLineStatus.Ok, null) : Different();
        }
        catch (JsonException)
        {
            return Unreadable();
        }
    }

    private bool IsExpected(JsonElement statusLine) =>
        statusLine.ValueKind == JsonValueKind.Object
        && statusLine.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && type.GetString() == "command"
        && statusLine.TryGetProperty("command", out var command) && command.ValueKind == JsonValueKind.String
        && string.Equals(command.GetString(), ExpectedCommand(), StringComparison.OrdinalIgnoreCase);

    private static ClaudeStatusLineCheckDto Missing() =>
        new(StatusLineStatus.StatusLineMissing,
            "Claude Code's user settings set no status line, so the Claude allowance cannot update. Add the statusLine command from the README. If an administrator sets it in Claude Code's managed settings, you can ignore this.");

    private static ClaudeStatusLineCheckDto Different() =>
        new(StatusLineStatus.StatusLineDifferent,
            "The statusLine in Claude Code's user settings is not the command that runs the installed script. Something changed it. Restore the command from the README. If an administrator sets it in Claude Code's managed settings, you can ignore this.");

    private static ClaudeStatusLineCheckDto Unreadable() =>
        new(StatusLineStatus.SettingsUnreadable,
            "Claude Code's user settings file could not be read (it may be locked or not valid JSON), so the status line could not be checked.");
}
