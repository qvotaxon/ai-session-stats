using System;
using System.IO;
using System.IO.Abstractions;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;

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

    /// <summary>The one sentence the uninstaller prints when a folder setting is not an own folder (issue #511); it names no option, path or user.</summary>
    public const string RefusedText = "Claude Code settings: not changed. A folder setting of Session Insights is not a folder in your own user profile, on a local drive, owned by your Windows account, so it is not used.";

    /// <summary>
    /// The refusal when a folder setting is not an own folder (issue #511). It runs before <see cref="InstallLayout"/>, touches no file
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
