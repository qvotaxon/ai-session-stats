using System;
using System.Collections.Generic;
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

/// <summary>The two sources whose folders the own-sessions confirmation covers (issue #657).</summary>
internal enum OwnFolderSource
{
    Claude,
    Copilot,
}

/// <summary>
/// One resolved source folder whose result raises the flag (issue #657): its source, its kind and, when it can be confirmed, the GUID
/// final path of the folder itself. <see cref="ToString"/> prints neither the path nor the hash input.
/// </summary>
internal sealed record RaisedSourceFolder(OwnFolderSource Source, OwnFolderResult Kind, string? FinalPath)
{
    public override string ToString() => $"RaisedSourceFolder {{ Source = {Source}, Kind = {Kind}, HasFinalPath = {FinalPath is not null} }}";
}

/// <summary>
/// The flags and the raised folders of one reading. <paramref name="Confirmable"/> is true when the reading did not fail, the profile was
/// resolved and every raised folder has a final path; nothing raised is confirmable too, as there is nothing to confirm.
/// </summary>
internal sealed record SourceFolderReading(FolderFlags Flags, IReadOnlyList<RaisedSourceFolder> Raised, bool Confirmable);

/// <summary>Reads the source folders once, with the final path of each raised one (issue #657).</summary>
internal interface IOwnSessionsFolders
{
    SourceFolderReading ReadSources();
}

/// <summary>The fixed labels of a source and of a raised kind, as stored in a confirmation: the kind label is the reason of the start-up error page.</summary>
internal static class OwnFolderLabels
{
    public static string Source(OwnFolderSource source) =>
        OwnSessionsLabels.Of(source == OwnFolderSource.Claude ? OwnSessionsSource.Claude : OwnSessionsSource.Copilot);

    public static string Kind(OwnFolderResult kind) => OwnFolderFailure.ReasonOf(kind);
}

/// <summary>
/// Reads the flags from the options, a probe and the network check of the data root. Fail closed: when the probe fails in an expected way (the same exception types as <see cref="OwnFolderProbe"/>), the flag is raised, and the log line holds the
/// exception type only, never a path, a user name or a message. Any other exception type is a defect and propagates to the caller. The consent layer calls it (part 2 of #511) and decides what a propagated exception does there.
/// </summary>
internal sealed class FolderFlagsReader : IFolderFlagsReader, IOwnSessionsFolders
{
    private readonly IOptions<SessionInsightsOptions> options;
    private readonly Func<string, OwnFolderInspection> inspect;
    private readonly Func<string, bool> isNetwork;
    private readonly ILogger<FolderFlagsReader> logger;
    private readonly Func<string> userProfile;

    public FolderFlagsReader(
        IOptions<SessionInsightsOptions> options, Func<string, OwnFolderResult> probe, Func<string, bool> isNetwork, ILogger<FolderFlagsReader> logger)
        : this(options, path => new OwnFolderInspection(probe(path)), isNetwork, logger)
    {
    }

    private FolderFlagsReader(
        IOptions<SessionInsightsOptions> options, Func<string, OwnFolderInspection> inspect, Func<string, bool> isNetwork, ILogger<FolderFlagsReader> logger,
        Func<string>? userProfile = null)
    {
        this.userProfile = userProfile ?? (() => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        this.options = options;
        this.inspect = inspect;
        this.isNetwork = isNetwork;
        this.logger = logger;
    }

    /// <summary>
    /// A reader whose probe also gives the final path of each folder (issue #657). <paramref name="userProfile"/> is the profile path of the
    /// token, the system's by default; an empty one means the profile is unresolved.
    /// </summary>
    public static FolderFlagsReader FromInspection(
        IOptions<SessionInsightsOptions> options, Func<string, OwnFolderInspection> inspect, Func<string, bool> isNetwork, ILogger<FolderFlagsReader> logger,
        Func<string>? userProfile = null) =>
        new(options, inspect, isNetwork, logger, userProfile);

    public FolderFlags Read()
    {
        var settings = options.Value;
        try
        {
            return FolderFlags.Evaluate(settings, Environment.GetEnvironmentVariable, path => inspect(path).Kind, isNetwork);
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            return Failed(settings, ex);
        }
    }

    public SourceFolderReading ReadSources()
    {
        var settings = options.Value;
        try
        {
            var seen = new Dictionary<string, OwnFolderInspection>(StringComparer.OrdinalIgnoreCase);
            OwnFolderInspection Inspect(string path)
            {
                if (!seen.TryGetValue(path, out var found))
                {
                    found = inspect(path);
                    seen[path] = found;
                }

                return found;
            }

            var flags = FolderFlags.Evaluate(settings, Environment.GetEnvironmentVariable, path => Inspect(path).Kind, isNetwork);
            var folders = new (OwnFolderSource Source, string Path)[]
            {
                (OwnFolderSource.Claude, settings.ResolveClaudeRoot()),
                (OwnFolderSource.Claude, settings.ResolveClaudeConfigDir()),
                (OwnFolderSource.Copilot, settings.ResolveCopilotRoot()),
                (OwnFolderSource.Copilot, settings.ResolveCopilotHome()),
            };
            var raised = new List<RaisedSourceFolder>();
            foreach (var (source, path) in folders)
            {
                var inspection = Inspect(path);
                var entry = new RaisedSourceFolder(source, inspection.Kind, inspection.FinalPath);
                if (OwnFolderRules.RaisesFlag(inspection.Kind) && !raised.Contains(entry))
                {
                    raised.Add(entry);
                }
            }

            // An empty profile path makes the derived defaults relative; the probe refuses those before it reads the profile.
            var unresolved = string.IsNullOrWhiteSpace(userProfile()) || seen.Values.Any(i => i.ProfileUnresolved);
            if (unresolved)
            {
                logger.LogWarning("The user profile could not be resolved; usage history cannot be confirmed.");
            }

            return new SourceFolderReading(flags, raised, !unresolved && raised.All(r => r.FinalPath is not null));
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            return new SourceFolderReading(Failed(settings, ex), [], false);
        }
    }

    private static bool IsExpected(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or ExternalException or SecurityException;

    private FolderFlags Failed(SessionInsightsOptions settings, Exception ex)
    {
        logger.LogWarning("The folder flags could not be read ({ExceptionType}); the flag is raised.", ex.GetType().Name);
        // Both data root checks are asked again, so a failing source folder probe does not bring back a text that says "on your computer".
        var dataRoot = settings.ResolveDataRoot();
        return new FolderFlags(
            !string.IsNullOrWhiteSpace(settings.DataRoot),
            FolderFlags.LooksSynchronised(dataRoot, Environment.GetEnvironmentVariable),
            new[] { settings.ClaudeRoot, settings.CopilotRoot, settings.ClaudeConfigDir, settings.CopilotHome }.Any(v => !string.IsNullOrWhiteSpace(v)),
            false)
        {
            DataRootNetwork = isNetwork(dataRoot),
            NeedsOwnSessionsConfirmation = true,
        };
    }
}
