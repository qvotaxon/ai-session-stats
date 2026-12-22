using System;
using System.Linq;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Infrastructure.Common;

/// <summary>Reads the folder flags of the running configuration (issue #511).</summary>
internal interface IFolderFlagsReader
{
    FolderFlags Read();
}

/// <summary>
/// Reads the flags from the options and a probe. Fail closed: when anything throws, the flag is raised, and the log line holds the
/// exception type only, never a path, a user name or a message. Nothing calls it in production yet; the consent layer does (part 2 of #511).
/// </summary>
internal sealed class FolderFlagsReader(IOptions<SessionInsightsOptions> options, Func<string, OwnFolderResult> probe, ILogger<FolderFlagsReader> logger)
    : IFolderFlagsReader
{
    public FolderFlags Read()
    {
        var settings = options.Value;
        try
        {
            return FolderFlags.Evaluate(settings, Environment.GetEnvironmentVariable, probe);
        }
        catch (Exception ex)
        {
            logger.LogWarning("The folder flags could not be read ({ExceptionType}); the flag is raised.", ex.GetType().Name);
            return new FolderFlags(
                !string.IsNullOrWhiteSpace(settings.DataRoot),
                false,
                new[] { settings.ClaudeRoot, settings.CopilotRoot, settings.ClaudeConfigDir, settings.CopilotHome }.Any(v => !string.IsNullOrWhiteSpace(v)),
                false)
            {
                NeedsOwnSessionsConfirmation = true,
            };
        }
    }
}
