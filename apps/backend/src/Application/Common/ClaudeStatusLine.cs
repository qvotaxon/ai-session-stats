namespace SessionInsights.Application.Common;

/// <summary>Where the app runs from, against the layout of ADR-0004: the installer and the updater put the app in the "app" folder of the data root and the pinned tools in its sibling "tools" folder.</summary>
public interface IInstallLayout
{
    /// <summary>True only when the server runs from the "app" folder of the data root, so never for a source or development run.</summary>
    bool IsInstalled { get; }

    /// <summary>The folder the server runs from, without a trailing separator.</summary>
    string AppPath { get; }

    /// <summary>The sibling "tools" folder of the app folder.</summary>
    string ToolsPath { get; }
}

/// <summary>The SHA-256 (hex) of the claude-statusline.ps1 and of the SessionInsights.StatusLine.exe that shipped with this build, computed at build time from the bytes that ship. The exe hash is empty in a build that was not given the executable (every test and CI build).</summary>
public sealed record StatusLineExpectation(string ScriptSha256, string ExeSha256);

public static class StatusLineStatus
{
    public const string Ok = "ok";
    public const string ScriptChanged = "scriptChanged";
    public const string StatusLineMissing = "statusLineMissing";
    public const string StatusLineDifferent = "statusLineDifferent";
    public const string SettingsUnreadable = "settingsUnreadable";
    public const string NotInstalled = "notInstalled";
}

public sealed record ClaudeStatusLineCheckDto(string Status, string? Message);

public interface IClaudeStatusLineChecker
{
    /// <summary>Compares the installed status line script and the user's statusLine setting with what this version expects. Reads nothing from the settings file but the statusLine key and keeps nothing.</summary>
    ClaudeStatusLineCheckDto Check();
}
