using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Common;

namespace SessionInsights.Infrastructure.Claude;

/// <summary>
/// The one-shot mode the uninstaller runs (<c>SessionInsights.Web.exe --remove-claude-protection</c>), while the exe still exists and
/// without starting the web host: it removes exactly the deny rules the opt-in adds, leaves everything else in the user's Claude Code
/// settings, writes nothing on failure and says what happened without naming a path. The exit code tells the caller; the uninstall goes on either way.
/// </summary>
public static class ClaudeProtectionCommand
{
    public const string Flag = "--remove-claude-protection";

    public const int Done = 0;
    public const int NotRemoved = 1;
    public const int SettingsChanged = 2;
    public const int Unexpected = 3;

    /// <summary>
    /// The one sentence the uninstaller prints, only when the Claude Code settings folder it would write to is refused (issues #511
    /// and #658); it names no option, variable, path or user.
    /// </summary>
    public const string RefusedText = "Claude Code settings: not changed. The Claude Code settings folder that Session Insights would use is not one of your own folders on a local drive, so it is not used.";

    /// <summary>
    /// Folders the uninstaller's removal never reads or writes: it touches only the settings.json of the resolved Claude Code
    /// config folder. If the removal ever reads or writes one of these folders, remove its name from this list.
    /// Fail closed protects against a new option, not against the removal starting to use one of these.
    /// </summary>
    private static readonly string[] NotUsedByRemoval =
    [
        nameof(SessionInsightsOptions.ClaudeRoot),
        nameof(SessionInsightsOptions.CopilotRoot),
        nameof(SessionInsightsOptions.CopilotHome),
        SessionInsightsOptions.CopilotHomeVariable,
    ];

    /// <summary>True when a refused folder is one the removal could use. Fail closed: every option not in the list above blocks.</summary>
    public static bool BlocksUninstall(IReadOnlyList<OwnFolderFailure> failures) =>
        failures.Any(f => !NotUsedByRemoval.Contains(f.Option, StringComparer.Ordinal));

    /// <summary>
    /// The refusal when the Claude Code settings folder is not an own folder (issues #511 and #658). It runs before <see cref="InstallLayout"/>, touches no file
    /// and prints one fixed sentence that covers every reason, so no option name, path or user name can reach the uninstaller log.
    /// </summary>
    public static int Refused(TextWriter output)
    {
        output.WriteLine(RefusedText);
        return NotRemoved;
    }

    public static int Run(IFileSystem fs, SessionInsightsOptions options, string baseDirectory, TextWriter output)
    {
        var wrapped = Microsoft.Extensions.Options.Options.Create(options);
        var layout = new InstallLayout(fs, wrapped, baseDirectory);
        if (!layout.IsInstalled)
        {
            output.WriteLine("Claude Code settings: skipped, this is not an installed copy.");
            return Done;
        }

        try
        {
            new ClaudeProtection(fs, wrapped, layout).RemoveAllForUninstall();
            output.WriteLine("Claude Code settings: the deny rules of Session Insights are removed, if they were there.");
            return Done;
        }
        catch (UnprocessableException ex)
        {
            output.WriteLine("Claude Code settings: not changed. " + ex.Message);
            return NotRemoved;
        }
        catch (ConflictException)
        {
            output.WriteLine("Claude Code settings: not changed, the file changed while it was being updated.");
            return SettingsChanged;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            output.WriteLine("Claude Code settings: not changed, unexpected " + ex.GetType().Name + ".");
            return Unexpected;
        }
    }
}
