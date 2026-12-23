using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SessionInsights.Application.Common;

public sealed class SessionInsightsOptions
{
    public const string SectionName = "SessionInsights";

    /// <summary>The environment variable the Claude Code CLI reads for its config folder.</summary>
    public const string ClaudeConfigDirVariable = "CLAUDE_CONFIG_DIR";

    /// <summary>The environment variable the Copilot CLI reads for its home folder.</summary>
    public const string CopilotHomeVariable = "COPILOT_HOME";

    /// <summary>Overrides the folder the Copilot sessions are read from. A configured value must be one of the user's own folders (see <see cref="OwnFolderRules"/>), or the app does not start.</summary>
    public string? CopilotRoot { get; set; }

    /// <summary>Overrides the folder the Claude Code transcripts are read from. A configured value must be one of the user's own folders (see <see cref="OwnFolderRules"/>), or the app does not start.</summary>
    public string? ClaudeRoot { get; set; }
    public string? DataRoot { get; set; }

    /// <summary>
    /// Set CLAUDE_CONFIG_DIR for report runs and read the Claude Code settings from this folder. A configured value must be one of the
    /// user's own folders (see <see cref="OwnFolderRules"/>), or the app does not start.
    /// </summary>
    public string? ClaudeConfigDir { get; set; }

    /// <summary>
    /// Set COPILOT_HOME for report runs and read the Copilot sessions from this home. A configured value must be one of the user's own
    /// folders (see <see cref="OwnFolderRules"/>), or the app does not start.
    /// </summary>
    public string? CopilotHome { get; set; }
    public TimeSpan ReportTimeout { get; set; } = TimeSpan.FromMinutes(10);
    public string CopilotCliPath { get; set; } = "copilot";
    public string ClaudeCliPath { get; set; } = "claude";
    public string? StaticFilesPath { get; set; }
    public string HarnessPluginName { get; set; } = "msdc-harness";
    public string HarnessMarketplace { get; set; } = "msdc-plugins";
    public int Port { get; set; } = 5180;
    public TimeSpan IndexRefreshInterval { get; set; } = TimeSpan.FromSeconds(15);

    public bool HasValidHarnessNames() => IsHarnessName(HarnessPluginName) && IsHarnessName(HarnessMarketplace);

    private static bool IsHarnessName(string? value) =>
        value is { Length: > 0 and <= 100 } && char.IsAsciiLetterOrDigit(value[0])
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

    public string ResolveCopilotRoot() =>
        !string.IsNullOrWhiteSpace(CopilotRoot) ? CopilotRoot : Path.Combine(ResolveCopilotHome(), "session-state");

    /// <summary>
    /// The COPILOT_HOME a spawned Copilot CLI uses: the configured home, else the inherited variable, else the profile default.
    /// An inherited value is checked at start (see <see cref="InheritedSourceFolders"/>).
    /// </summary>
    public string ResolveCopilotHome() => ResolveCopilotHome(Environment.GetEnvironmentVariable);

    /// <summary>The same resolution as <see cref="ResolveCopilotHome()"/>, reading the variable through <paramref name="environment"/>.</summary>
    public string ResolveCopilotHome(Func<string, string?> environment) =>
        Home(CopilotHome, CopilotHomeVariable, ".copilot", environment).Value;

    public string ResolveClaudeRoot() =>
        !string.IsNullOrWhiteSpace(ClaudeRoot) ? ClaudeRoot : Path.Combine(ResolveClaudeConfigDir(), "projects");

    /// <summary>
    /// The Claude Code config folder (it holds the user's settings.json): the configured folder, else CLAUDE_CONFIG_DIR, else the profile
    /// default. An inherited value is checked at start (see <see cref="InheritedSourceFolders"/>).
    /// </summary>
    public string ResolveClaudeConfigDir() => ResolveClaudeConfigDir(Environment.GetEnvironmentVariable);

    /// <summary>The same resolution as <see cref="ResolveClaudeConfigDir()"/>, reading the variable through <paramref name="environment"/>.</summary>
    public string ResolveClaudeConfigDir(Func<string, string?> environment) =>
        Home(ClaudeConfigDir, ClaudeConfigDirVariable, ".claude", environment).Value;

    /// <summary>
    /// The home folders that come from an inherited environment variable: the Claude Code config folder and the Copilot home, in that
    /// order, each with its variable name and the value <see cref="ResolveClaudeConfigDir(Func{string, string})"/> and
    /// <see cref="ResolveCopilotHome(Func{string, string})"/> return. It comes from the same resolution, so the value checked is the value used
    /// as long as the process does not change its own environment. A home whose option is configured, and a variable that is blank, is not
    /// listed.
    /// </summary>
    public IReadOnlyList<(string Variable, string Value)> InheritedSourceFolders(Func<string, string?> environment)
    {
        var inherited = new List<(string Variable, string Value)>();
        var claude = Home(ClaudeConfigDir, ClaudeConfigDirVariable, ".claude", environment);
        if (claude.Origin == FolderOrigin.Inherited)
        {
            inherited.Add((ClaudeConfigDirVariable, claude.Value));
        }

        var copilot = Home(CopilotHome, CopilotHomeVariable, ".copilot", environment);
        if (copilot.Origin == FolderOrigin.Inherited)
        {
            inherited.Add((CopilotHomeVariable, copilot.Value));
        }

        return inherited;
    }

    public string ResolveDataRoot() =>
        !string.IsNullOrWhiteSpace(DataRoot)
            ? DataRoot
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SessionInsights");

    private static string UserProfile() => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private enum FolderOrigin
    {
        Configured,
        Inherited,
        Default,
    }

    /// <summary>One resolution for a home folder, with where the value came from. Blank (null, empty or white space) means not set.</summary>
    private static (string Value, FolderOrigin Origin) Home(string? configured, string variable, string defaultName, Func<string, string?> environment)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return (configured, FolderOrigin.Configured);
        }

        var inherited = environment(variable);
        return !string.IsNullOrWhiteSpace(inherited)
            ? (inherited, FolderOrigin.Inherited)
            : (Path.Combine(UserProfile(), defaultName), FolderOrigin.Default);
    }
}
