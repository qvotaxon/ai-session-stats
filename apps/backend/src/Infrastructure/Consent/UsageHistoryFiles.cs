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
        var folderExists = fs.Directory.Exists(folder);
        return new UsageHistoryFileFacts(
            AnswersOf(record, ConsentKinds.UsageHistory),
            AnswersOf(record, ConsentKinds.AgentNames),
            [.. AsideFileFacts()],
            folderExists ? fs.Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Sum(path => SizeOf(path) ?? 0) : 0,
            NamesHeld(folder),
            fs.File.Exists(fs.Path.Combine(folder, SnapshotFiles.SaltFileName)),
            folderExists,
            consents.Root,
            flags.Read());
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

    private bool NamesHeld(string folder)
    {
        var names = fs.Path.Combine(folder, SnapshotFiles.NamesFolderName);
        return fs.Directory.Exists(names) && fs.Directory.GetFiles(names, "*.jsonl", SearchOption.TopDirectoryOnly).Length > 0;
    }
}
