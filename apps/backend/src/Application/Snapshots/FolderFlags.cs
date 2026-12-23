using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SessionInsights.Application.Common;

namespace SessionInsights.Application.Snapshots;

/// <summary>
/// What the folders say about the data root and the sources (issue #549). The first two choose a consent text variant; the last two
/// guard the own-sessions rule of ADR-0017. The members after the positional ones come from the own-folder check of issue #511.
/// </summary>
/// <param name="DataRootConfigured">The data root is configured, not the default user folder.</param>
/// <param name="DataRootSynchronised">The data root looks synchronised.</param>
/// <param name="SourceOrConfigFolderConfigured">A source root or config folder is configured.</param>
/// <param name="ProcessUserDiffersFromSourceOwner">The process user is not the owner of a source folder.</param>
public sealed record FolderFlags(
    bool DataRootConfigured,
    bool DataRootSynchronised,
    bool SourceOrConfigFolderConfigured,
    bool ProcessUserDiffersFromSourceOwner)
{
    private static readonly string[] SyncVariables = ["OneDrive", "OneDriveCommercial", "OneDriveConsumer"];
    private static readonly string[] SyncSegments = ["Dropbox", "Google Drive", "iCloudDrive", "Box"];

    /// <summary>The data root is on a network location.</summary>
    public bool DataRootNetwork { get; init; }

    /// <summary>The source folders that are outside the profile but owned by the user (Q-12): informational, raises no flag.</summary>
    public bool SourceFolderOutsideProfile { get; init; }

    /// <summary>A resolved source folder is not known to be the user's own, so the flag of issue #549 is raised.</summary>
    public bool NeedsOwnSessionsConfirmation { get; init; }

    /// <summary>The kinds that raised the flag (no path, no name), without repeats; empty when none did.</summary>
    public IReadOnlyList<OwnFolderResult> RaisedSourceFlags { get; init; } = [];

    /// <summary>
    /// Reads the flags from the options and from three lookups, which are the environment, the own-folder check of a resolved folder
    /// and the network check of the data root; they are parameters so that the rules run without a real environment or disk.
    /// </summary>
    public static FolderFlags Evaluate(
        SessionInsightsOptions options,
        Func<string, string?> environment,
        Func<string, OwnFolderResult> classify,
        Func<string, bool> isNetwork)
    {
        var dataRoot = options.ResolveDataRoot();
        var configuredRoot = !string.IsNullOrWhiteSpace(options.DataRoot);
        var synchronised = LooksSynchronised(dataRoot, environment);
        var sourceConfigured = new[] { options.ClaudeRoot, options.CopilotRoot, options.ClaudeConfigDir, options.CopilotHome }
            .Any(value => !string.IsNullOrWhiteSpace(value));

        // The four resolved folders, configured or inherited or default; a folder that is not own raises the flag (the table of issue #511).
        var results = new[] { options.ResolveClaudeRoot(), options.ResolveCopilotRoot(), options.ResolveClaudeConfigDir(), options.ResolveCopilotHome() }
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(classify)
            .ToList();
        var raised = results.Where(OwnFolderRules.RaisesFlag).Distinct().ToList();
        return new FolderFlags(
            configuredRoot,
            synchronised,
            sourceConfigured,
            results.Any(r => r is OwnFolderResult.OtherOwner or OwnFolderResult.OwnerUnknown))
        {
            DataRootNetwork = isNetwork(dataRoot),
            SourceFolderOutsideProfile = results.Contains(OwnFolderResult.OutsideProfile),
            NeedsOwnSessionsConfirmation = raised.Count > 0,
            RaisedSourceFlags = raised,
        };
    }

    /// <summary>The data root looks synchronised, judged from its path text and the OneDrive variables; no disk is read.</summary>
    public static bool LooksSynchronised(string dataRoot, Func<string, string?> environment)
    {
        var full = Normalise(dataRoot);
        foreach (var variable in SyncVariables)
        {
            if (environment(variable) is { Length: > 0 } value && IsUnder(full, Normalise(value)))
            {
                return true;
            }
        }

        var segments = full.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Any(s => SyncSegments.Contains(s, StringComparer.OrdinalIgnoreCase));
    }

    private static string Normalise(string path) => path.Replace('\\', '/').TrimEnd('/');

    private static bool IsUnder(string path, string folder) =>
        folder.Length > 0 && (string.Equals(path, folder, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase));
}
