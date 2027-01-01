using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.UsageHistory;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Infrastructure.Snapshots;

namespace SessionInsights.Infrastructure.Consent;

/// <summary>
/// The file facts of the usage history endpoints (#554, D1). Reads through <see cref="ConsentStore.Load"/> (which never renames aside)
/// and lists the folders; it never takes the store lock and never writes, so it creates no folder and no lock file.
/// </summary>
internal sealed class UsageHistoryFiles(ConsentStore consents, IFileSystem fs, IFolderFlagsReader flags) : IUsageHistoryFiles
{
    public UsageHistoryFileFacts Read()
    {
        var record = consents.Load();
        var folder = fs.Path.Combine(consents.Root, SnapshotFiles.FolderName);
        var history = AnswersOf(record, ConsentKinds.UsageHistory);

        // After a withdrawal the card says what is left, so a listing that fails is "not known" there and no failed answer (#924).
        var withdrawn = ClearAnswer.WithdrawalRecorded(history);
        var unknown = false;
        T Listed<T>(Func<T> list, T notKnown)
        {
            try
            {
                return list();
            }
            catch (Exception ex) when (withdrawn && ex is IOException or UnauthorizedAccessException)
            {
                unknown = true;
                return notKnown;
            }
        }

        var asides = Listed<AsideFileFact[]>(() => [.. AsideFileFacts()], []);
        var bytes = Listed(() => OwnBytes(folder), 0L);
        var names = Listed(() => NamesHeld(folder), false);
        var exists = Listed(() => SnapshotFiles.HoldsSnapshotsData(fs, consents.Root, checkContent: false), true);
        var key = fs.Path.Combine(consents.Root, FolderConfirmationKey.FileName);
        return new UsageHistoryFileFacts(
            history,
            AnswersOf(record, ConsentKinds.AgentNames),
            asides,
            bytes,
            names,
            fs.File.Exists(fs.Path.Combine(folder, SnapshotFiles.SaltFileName)),
            exists,
            consents.Root,
            flags.Read(),
            fs.File.Exists(key) || fs.File.Exists(key + ".tmp"),
            unknown,
            record.Problem);
    }

    /// <summary>The set-aside consent files with their size; a file that vanished between the listing and now is left out.</summary>
    private IEnumerable<AsideFileFact> AsideFileFacts()
    {
        foreach (var path in consents.AsideFiles())
        {
            if (SizeOf(path) is { } bytes)
            {
                yield return new AsideFileFact(fs.Path.GetFileName(path), bytes);
            }
        }
    }

    /// <summary>The size of the files with one of the app's names (issue #695), by name only: no file is opened.</summary>
    private long OwnBytes(string folder) =>
        SnapshotFiles.OwnFilesIn(fs, folder, OwnSnapshotFiles.Place.Root, checkContent: false)
            .Concat(SnapshotFiles.OwnFilesIn(fs, fs.Path.Combine(folder, SnapshotFiles.NamesFolderName), OwnSnapshotFiles.Place.Names, checkContent: false))
            .Sum(path => SizeOf(path) ?? 0);

    /// <summary>The size of a file; null when it vanished between the listing and now (another program removed it), which is not a failure.</summary>
    private long? SizeOf(string path)
    {
        try
        {
            return fs.FileInfo.New(path).Length;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static IReadOnlyList<ConsentAnswer> AnswersOf(ConsentRecord record, string kind) =>
        record.Health == ConsentFileHealth.Ok ? record.Answers(kind) : [];

    private bool NamesHeld(string folder) => SnapshotFiles.MonthFilesIn(fs, fs.Path.Combine(folder, SnapshotFiles.NamesFolderName)).Any();
}
