using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Linq;
using System.Security;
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
/// Reads the flags from the options, a probe and the network check of the data root. Fail closed: when the probe fails in an expected way (the same exception types as <see cref="OwnFolderProbe"/>), the flag is raised, and the log line holds the
/// exception type only, never a path, a user name or a message. Any other exception type is a defect and propagates to the caller. Nothing calls it in production yet; the consent layer will (part 2 of #511), and decides what a propagated exception does there.
/// </summary>
internal sealed class FolderFlagsReader(
    IOptions<SessionInsightsOptions> options, Func<string, OwnFolderResult> probe, Func<string, bool> isNetwork, ILogger<FolderFlagsReader> logger)
    : IFolderFlagsReader
{
    public FolderFlags Read()
    {
        var settings = options.Value;
        try
        {
            return FolderFlags.Evaluate(settings, Environment.GetEnvironmentVariable, probe, isNetwork);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or ExternalException or SecurityException)
        {
            logger.LogWarning("The folder flags could not be read ({ExceptionType}); the flag is raised.", ex.GetType().Name);
            return new FolderFlags(
                !string.IsNullOrWhiteSpace(settings.DataRoot),
                false,
                new[] { settings.ClaudeRoot, settings.CopilotRoot, settings.ClaudeConfigDir, settings.CopilotHome }.Any(v => !string.IsNullOrWhiteSpace(v)),
                false)
            {
                // Asked again, so a failing source folder probe does not bring back a text that says "on your computer".
                DataRootNetwork = isNetwork(settings.ResolveDataRoot()),
                NeedsOwnSessionsConfirmation = true,
            };
        }
    }
}
