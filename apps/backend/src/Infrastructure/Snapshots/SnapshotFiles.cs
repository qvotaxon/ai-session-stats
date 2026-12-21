using System.IO;
using System.IO.Abstractions;
using System.Linq;

namespace SessionInsights.Infrastructure.Snapshots;

/// <summary>The names of the files of the store, and the test that the consent layer applies to them (issue #549, "Kinds of grant").</summary>
internal static class SnapshotFiles
{
    public const string FolderName = "snapshots";
    public const string SaltFileName = "salt.json";
    public const string ClearedFileName = "cleared.json";
    public const string IndexFileName = "index.json";
    public const string ClearMarkerFileName = "snapshots.clear-pending";

    /// <summary>
    /// True when any file of the first-grant test exists in the data root: <c>salt.json</c>, a month file, the month index or
    /// <c>cleared.json</c>. A renamed-aside consent file is the consent layer's own and is not listed here.
    /// </summary>
    public static bool HoldsFirstGrantTestFiles(IFileSystem fs, string root)
    {
        var folder = fs.Path.Combine(root, FolderName);
        if (!fs.Directory.Exists(folder))
        {
            return false;
        }

        return fs.File.Exists(fs.Path.Combine(folder, SaltFileName))
            || fs.File.Exists(fs.Path.Combine(folder, IndexFileName))
            || fs.File.Exists(fs.Path.Combine(folder, ClearedFileName))
            || fs.Directory.GetFiles(folder, "*.jsonl", SearchOption.TopDirectoryOnly).Any();
    }
}
