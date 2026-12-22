using System.Linq;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Common;

namespace SessionInsights.Infrastructure.Consent;

/// <summary>
/// Whether the latest <c>usage-history</c> give covers the folders raised now (issue #657). Covered means: the reading can be confirmed,
/// at least one folder is raised, a key is held, and the give has an entry for every raised folder with the same source label, the same
/// kind label and the hash of that folder's current final path under that key. Anything else, an unknown label and a malformed hash
/// included, is not covered. Pure: no disk, no clock.
/// </summary>
internal static class OwnSessionsCoverage
{
    public static bool IsCovered(SourceFolderReading reading, ConsentAnswer? latestGive, byte[]? key)
    {
        if (!reading.Confirmable || reading.Raised.Count == 0 || key is null || latestGive?.FolderConfirmation is not { } confirmation)
        {
            return false;
        }

        return reading.Raised.All(raised =>
        {
            var source = OwnFolderLabels.Source(raised.Source);
            var kind = OwnFolderLabels.Kind(raised.Kind);
            return raised.FinalPath is { } path
                && confirmation.Folders.Any(f => f.Source == source && f.Kind == kind && FolderConfirmationHash.Matches(key, source, path, f.Hash));
        });
    }
}
