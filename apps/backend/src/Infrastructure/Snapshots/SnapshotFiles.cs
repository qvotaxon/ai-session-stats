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
    public const string LockFileName = "snapshots.lock";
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
    /// usage rows and for name rows; a file that is provably somebody else's does not count. The caller holds the store lock, so no
    /// write is half done.
    /// </summary>
    public static bool HoldsUsageRows(IFileSystem fs, string root)
    {
        var folder = fs.Path.Combine(root, FolderName);
        return OwnMonthFilesIn(fs, folder, OwnSnapshotFiles.Place.Root).Any() || PendingJournals(fs, folder).Any(journal => journal.Usage);
    }

    /// <summary>True when name rows are on disk: a name file, or a journal with a name set that is not empty (see <see cref="HoldsUsageRows"/>).</summary>
    public static bool HoldsNameRows(IFileSystem fs, string root)
    {
        var folder = fs.Path.Combine(root, FolderName);
        return OwnMonthFilesIn(fs, fs.Path.Combine(folder, NamesFolderName), OwnSnapshotFiles.Place.Names).Any()
            || PendingJournals(fs, folder).Any(journal => journal.Names);
    }

    /// <summary>
    /// The files directly in <paramref name="folder"/> with the whole name of a month file (<see cref="OwnSnapshotFiles.IsMonthFile"/>):
    /// the month files of <c>snapshots/</c> or the name files of <c>names/</c>. By name only, no file is opened; a missing folder has none.
    /// </summary>
    public static IEnumerable<string> MonthFilesIn(IFileSystem fs, string folder) =>
        fs.Directory.Exists(folder)
            ? fs.Directory.GetFiles(folder).Where(path => OwnSnapshotFiles.IsMonthFile(fs.Path.GetFileName(path)))
            : [];

    /// <summary>
    /// The files of <see cref="MonthFilesIn"/> without those that are provably somebody else's. The files are opened, so the caller
    /// holds the store lock.
    /// </summary>
    public static IEnumerable<string> OwnMonthFilesIn(IFileSystem fs, string folder, OwnSnapshotFiles.Place place) =>
        MonthFilesIn(fs, folder).Where(path => IsOwnFile(fs, path, place, checkContent: true));

    /// <summary>
    /// The files directly in <paramref name="folder"/> that are the app's own (<see cref="IsOwnFile"/>). The folder is listed once and
    /// the names are matched here, never with a search pattern; a missing folder has none.
    /// </summary>
    public static IEnumerable<string> OwnFilesIn(IFileSystem fs, string folder, OwnSnapshotFiles.Place place, bool checkContent) =>
        fs.Directory.Exists(folder)
            ? fs.Directory.GetFiles(folder).Where(path => IsOwnFile(fs, path, place, checkContent))
            : [];

    /// <summary>
    /// The rule of <see cref="OwnSnapshotFiles"/> for one file. With <paramref name="checkContent"/> a listed file is opened, so the
    /// caller holds the store lock; it is shared for writing and deleting and closed before this returns. Without it the name alone
    /// decides, which can only say "ours" too often. A file that cannot be opened is ours.
    /// </summary>
    public static bool IsOwnFile(IFileSystem fs, string path, OwnSnapshotFiles.Place place, bool checkContent)
    {
        if (OwnSnapshotFiles.Find(place, fs.Path.GetFileName(path)) is not { } kind)
        {
            return false;
        }

        if (!checkContent)
        {
            return true;
        }

        try
        {
            using var content = fs.FileStream.New(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return !kind.IsProvablyForeign(content);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>
    /// True when <c>snapshots/</c> holds something of ours: a file of ours, or <c>names/</c> with one, or an empty one of the two folders,
    /// which an unfinished withdrawal can leave. A folder that holds only files of somebody else's does not count. A folder that
    /// cannot be listed (a link whose target is gone) counts, so that it is never reported as deleted.
    /// </summary>
    public static bool HoldsSnapshotsData(IFileSystem fs, string root, bool checkContent)
    {
        var folder = fs.Path.Combine(root, FolderName);
        return HoldsOwnData(fs, folder, OwnSnapshotFiles.Place.Root, checkContent)
            || HoldsNamesData(fs, root, checkContent);
    }

    /// <summary>
    /// The same for <c>names/</c> alone: it holds a file of ours, or nothing at all. Also true when <c>snapshots/</c> exists and cannot be
    /// listed (a link whose target is gone), because <c>names/</c> then looks absent while it may still hold names.
    /// </summary>
    public static bool HoldsNamesData(IFileSystem fs, string root, bool checkContent) =>
        CannotBeListed(fs, fs.Path.Combine(root, FolderName))
        || HoldsOwnData(fs, fs.Path.Combine(root, FolderName, NamesFolderName), OwnSnapshotFiles.Place.Names, checkContent);

    private static bool CannotBeListed(IFileSystem fs, string folder)
    {
        if (!fs.Directory.Exists(folder))
        {
            return false;
        }

        try
        {
            _ = fs.Directory.GetFileSystemEntries(folder);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static bool HoldsOwnData(IFileSystem fs, string folder, OwnSnapshotFiles.Place place, bool checkContent)
    {
        if (!fs.Directory.Exists(folder))
        {
            return false;
        }

        try
        {
            return fs.Directory.GetFileSystemEntries(folder).Length == 0 || OwnFilesIn(fs, folder, place, checkContent).Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>What the journal and its temp file hold, each when present. Their rows stay on disk while consent is not given.</summary>
    private static IEnumerable<(bool Usage, bool Names)> PendingJournals(IFileSystem fs, string folder)
    {
        foreach (var name in new[] { JournalFileName, JournalFileName + ".tmp" })
        {
            var path = fs.Path.Combine(folder, name);
            if (fs.File.Exists(path) && IsOwnFile(fs, path, OwnSnapshotFiles.Place.Root, checkContent: true))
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
