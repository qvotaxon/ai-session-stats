using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text.Json;

namespace SessionInsights.Infrastructure.Snapshots;

/// <summary>The names of the files of the store, and the test that the consent layer applies to them (issue #549, "Kinds of grant").</summary>
internal static class SnapshotFiles
{
    public const string FolderName = "snapshots";
    public const string SaltFileName = "salt.json";
    public const string ClearedFileName = "cleared.json";
    public const string IndexFileName = "index.json";
    public const string ClearMarkerFileName = "snapshots.clear-pending";
    public const string NamesFolderName = "names";
    public const string JournalFileName = "write-pending.json";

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
            || MonthFilesIn(fs, folder).Any();
    }

    /// <summary>
    /// True when usage rows are on disk: a month file, or a journal with at least one row. A journal that cannot be read counts, for
    /// usage rows and for name rows. The caller holds the store lock, so no write is half done.
    /// </summary>
    public static bool HoldsUsageRows(IFileSystem fs, string root)
    {
        var folder = fs.Path.Combine(root, FolderName);
        return HasRowFiles(fs, folder) || PendingJournals(fs, folder).Any(journal => journal.Usage);
    }

    /// <summary>True when name rows are on disk: a name file, or a journal with a name set that is not empty (see <see cref="HoldsUsageRows"/>).</summary>
    public static bool HoldsNameRows(IFileSystem fs, string root)
    {
        var folder = fs.Path.Combine(root, FolderName);
        return HasRowFiles(fs, fs.Path.Combine(folder, NamesFolderName)) || PendingJournals(fs, folder).Any(journal => journal.Names);
    }

    /// <summary>
    /// The files directly in <paramref name="folder"/> with the whole name of a month file (<see cref="OwnSnapshotFiles.IsMonthFile"/>):
    /// the month files of <c>snapshots/</c> or the name files of <c>names/</c>. By name only, no file is opened; a missing folder has none.
    /// </summary>
    public static IEnumerable<string> MonthFilesIn(IFileSystem fs, string folder) =>
        fs.Directory.Exists(folder)
            ? fs.Directory.GetFiles(folder).Where(path => OwnSnapshotFiles.IsMonthFile(fs.Path.GetFileName(path)))
            : [];

    private static bool HasRowFiles(IFileSystem fs, string folder) => MonthFilesIn(fs, folder).Any();

    /// <summary>What the journal and its temp file hold, each when present. Their rows stay on disk while consent is not given.</summary>
    private static IEnumerable<(bool Usage, bool Names)> PendingJournals(IFileSystem fs, string folder)
    {
        foreach (var name in new[] { JournalFileName, JournalFileName + ".tmp" })
        {
            var path = fs.Path.Combine(folder, name);
            if (fs.File.Exists(path))
            {
                yield return ReadJournal(fs, path);
            }
        }
    }

    private static (bool Usage, bool Names) ReadJournal(IFileSystem fs, string path)
    {
        try
        {
            using var document = JsonDocument.Parse(fs.File.ReadAllText(path));
            var journal = document.RootElement;
            var usage = journal.GetProperty("rows").GetArrayLength() > 0;
            var names = journal.TryGetProperty("names", out var sets)
                && sets.ValueKind != JsonValueKind.Null
                && sets.EnumerateArray().Any(set => set.GetProperty("names").GetArrayLength() > 0);
            return (usage, names);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException or KeyNotFoundException)
        {
            // Something is on disk that nobody can rule out: saying it is stored is the smaller error.
            return (true, true);
        }
    }
}
