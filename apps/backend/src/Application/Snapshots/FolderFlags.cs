using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SessionInsights.Application.Common;

namespace SessionInsights.Application.Snapshots;

/// <summary>
/// What the folders say about the data root and the sources (issue #549). The first two choose a consent text variant; the last two
/// guard the own-sessions rule of ADR-0017.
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

    /// <summary>
    /// Reads the flags from the options and from two lookups, which are the environment and the owner of a folder; they are
    /// parameters so that the rules run without a real environment. <paramref name="ownerOf"/> returns null when the owner is not known.
    /// </summary>
    public static FolderFlags Evaluate(
        SessionInsightsOptions options,
        Func<string, string?> environment,
        Func<string, string?> ownerOf,
        string? currentUser)
    {
        var dataRoot = options.ResolveDataRoot();
        var configuredRoot = !string.IsNullOrWhiteSpace(options.DataRoot);
        var synchronised = IsSynchronised(dataRoot, environment);
        var sourceConfigured = new[] { options.ClaudeRoot, options.CopilotRoot, options.ClaudeConfigDir, options.CopilotHome }
            .Any(value => !string.IsNullOrWhiteSpace(value));
        var differs = currentUser is not null && new[] { options.ResolveClaudeRoot(), options.ResolveCopilotRoot() }
            .Select(ownerOf)
            .Any(owner => owner is not null && !string.Equals(owner, currentUser, StringComparison.OrdinalIgnoreCase));
        return new FolderFlags(configuredRoot, synchronised, sourceConfigured, differs);
    }

    private static bool IsSynchronised(string dataRoot, Func<string, string?> environment)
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
