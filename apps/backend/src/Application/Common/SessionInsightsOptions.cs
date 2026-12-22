using System;
using System.IO;
using System.Linq;

namespace SessionInsights.Application.Common;

public sealed class SessionInsightsOptions
{
    public const string SectionName = "SessionInsights";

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

    /// <summary>The COPILOT_HOME a spawned Copilot CLI uses: the configured home, else the inherited variable, else the profile default.</summary>
    public string ResolveCopilotHome() =>
        FirstConfigured(CopilotHome, Environment.GetEnvironmentVariable("COPILOT_HOME")) ?? Path.Combine(UserProfile(), ".copilot");

    public string ResolveClaudeRoot() =>
        !string.IsNullOrWhiteSpace(ClaudeRoot) ? ClaudeRoot : Path.Combine(ResolveClaudeConfigDir(), "projects");

    /// <summary>The Claude Code config folder (it holds the user's settings.json): the configured folder, else CLAUDE_CONFIG_DIR, else the profile default.</summary>
    public string ResolveClaudeConfigDir() =>
        FirstConfigured(ClaudeConfigDir, Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR")) ?? Path.Combine(UserProfile(), ".claude");

    public string ResolveDataRoot() =>
        !string.IsNullOrWhiteSpace(DataRoot)
            ? DataRoot
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SessionInsights");

    private static string UserProfile() => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private static string? FirstConfigured(string? configured, string? environment) =>
        !string.IsNullOrWhiteSpace(configured) ? configured : !string.IsNullOrWhiteSpace(environment) ? environment : null;
}
