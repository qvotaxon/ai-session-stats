using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using SessionInsights.Infrastructure.Snapshots;

namespace SessionInsights.Infrastructure.Insights;

/// <summary>The file operations the insights stores share: a write by temp file, flush and replace, and the rule of issue #695.</summary>
internal static class InsightsFiles
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// Makes <paramref name="folder"/> with access for the current user only. False when the rule cannot be set: nothing may then be
    /// written there, and a folder that is still empty is removed again.
    /// </summary>
    public static bool TryCreateRestrictedFolder(IFileSystem fs, ILogger logger, ISnapshotFolderAccess access, string folder)
    {
        SetAsideFileAtFolder(fs, logger, folder);
        fs.Directory.CreateDirectory(folder);
        if (access.TryRestrictToCurrentUser(folder))
        {
            return true;
        }

        if (!fs.Directory.EnumerateFileSystemEntries(folder).Any())
        {
            fs.Directory.Delete(folder);
        }

        return false;
    }

    /// <summary>
    /// Writes <paramref name="path"/> through <c>path.tmp</c>. What the write would destroy and is not the app's own is renamed aside
    /// first, with its content unchanged.
    /// </summary>
    public static void WriteAtomic(IFileSystem fs, ILogger logger, string path, ReadOnlySpan<byte> bytes, OwnSnapshotFiles.Kind kind)
    {
        var temp = path + OwnInsightsFiles.TempSuffix;
        SetAside(fs, logger, temp, kind);
        using (var stream = fs.FileStream.New(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }

        SetAside(fs, logger, path, kind);
        fs.File.Move(temp, path, overwrite: true);
    }

    public static void WriteAtomic(IFileSystem fs, ILogger logger, string path, string text, OwnSnapshotFiles.Kind kind) =>
        WriteAtomic(fs, logger, path, Utf8.GetBytes(text), kind);

    /// <summary>True when something is at <paramref name="path"/> that a write must not destroy: a folder, or a file that is provably somebody else's.</summary>
    public static bool IsForeign(IFileSystem fs, string path, OwnSnapshotFiles.Kind kind)
    {
        if (fs.Directory.Exists(path))
        {
            return true;
        }

        if (!fs.File.Exists(path))
        {
            return false;
        }

        try
        {
            using var content = fs.FileStream.New(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return kind.IsProvablyForeign(content);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>A file above this size is not read to judge it. Far above anything the app writes in one file.</summary>
    public const int MaxContentBytes = 32 * 1024 * 1024;

    private const int LargestPage = 65536;

    /// <summary>SQLite's default, which our database keeps.</summary>
    private const int OwnPageSize = 4096;

    /// <summary>
    /// The content check of a renamed-aside database, shared with the uninstall. It goes by its name, which only the app makes,
    /// unless its content may be somebody else's: a SQLite file without our mark, or a complete JSON document. A file that is no
    /// SQLite file and too large to read as JSON stays. A file that cannot be read throws: that is not an answer.
    /// </summary>
    public static bool IsRemovableCopy(IFileSystem fs, string path) =>
        DatabaseHeader(fs, path) is { } header
            ? header.Marked
            : fs.FileInfo.New(path).Length <= MaxContentBytes && !IsCompleteJson(fs, path);

    /// <summary>
    /// True when a database that fails <see cref="IsRemovableCopy"/> still shows our own format: our <c>application_id</c> in its
    /// <c>-wal</c>, or the text of our ratings table in its first page. Never for a complete JSON document, and never by the name.
    /// A file that cannot be read throws. The uninstall does not use it (#629, owner decisions).
    /// </summary>
    public static bool CarriesTrace(IFileSystem fs, string path)
    {
        var (content, length, hasHeader) = FirstPage(fs, path);
        if (!hasHeader)
        {
            // A file too large to parse counts as a document when it starts as one, so that it is kept.
            var start = content.AsSpan().TrimStart("\u00EF\u00BB\u00BF \t\r\n"u8);
            if (length <= MaxContentBytes ? IsCompleteJson(fs, path) : start.Length > 0 && start[0] is (byte)'{' or (byte)'[')
            {
                return false;
            }
        }

        if (HoldsRatingsTable(content))
        {
            return true;
        }

        // Another program's database stays theirs, whatever its -wal holds.
        if (hasHeader && DatabaseVersionProbe.ReadHeader(content) is not { Marked: true })
        {
            return false;
        }

        var walPath = path + OwnInsightsFiles.WalSuffix;
        if (!fs.File.Exists(walPath))
        {
            return false;
        }

        using var wal = fs.File.Open(walPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return DatabaseVersionProbe.WalHasOwnMark(wal);
    }

    /// <summary>
    /// Whether <c>insights.db</c> may be opened, judged by the bytes of the main file alone: our mark or our table text in a SQLite
    /// file, and without a SQLite header anything the content check calls ours. SQLite writes a <c>-wal</c> into whatever lies
    /// beside it, so the <c>-wal</c> never counts here. A file that cannot be read throws.
    /// </summary>
    public static bool MainFileMayBeOpened(IFileSystem fs, string path)
    {
        var (content, length, hasHeader) = FirstPage(fs, path);
        return hasHeader
            ? DatabaseVersionProbe.ReadHeader(content) is { Marked: true } || HoldsRatingsTable(content)
            : length <= MaxContentBytes && !IsCompleteJson(fs, path);
    }

    /// <summary>True when the first page of <paramref name="path"/> holds the text of our ratings table.</summary>
    public static bool FirstPageHoldsRatingsTable(IFileSystem fs, string path) => HoldsRatingsTable(FirstPage(fs, path).Content);

    private static bool HoldsRatingsTable(ReadOnlySpan<byte> page) =>
        page.IndexOf(Utf8.GetBytes(DatabaseMigrations.EffortRatingsTable)) >= 0;

    /// <summary>
    /// The first page, by the page size a SQLite header gives; without a header by the page size of our own database. A later page
    /// can hold any program's rows, which must never count.
    /// </summary>
    private static (byte[] Content, long Length, bool HasHeader) FirstPage(IFileSystem fs, string path)
    {
        var page = new byte[LargestPage];
        int read;
        long length;
        using (var file = fs.File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            length = file.Length;
            read = file.ReadAtLeast(page, page.Length, throwOnEndOfStream: false);
        }

        var hasHeader = DatabaseVersionProbe.ReadHeader(page) is not null;
        var size = OwnPageSize;
        if (hasHeader)
        {
            var declared = BinaryPrimitives.ReadUInt16BigEndian(page.AsSpan(16));
            size = declared == 1 ? LargestPage : declared;
        }

        return (page[..Math.Min(read, size)], length, hasHeader);
    }

    /// <summary>What a purge, and a delete by the user, may remove under a database name: the content check or the trace.</summary>
    public static bool IsOwnCopy(IFileSystem fs, string path) =>
        // The trace first: it reads beside a connection that has our own database open, the content check does not.
        CarriesTrace(fs, path) || IsRemovableCopy(fs, path);

    public static (int Version, bool Marked)? DatabaseHeader(IFileSystem fs, string path)
    {
        Span<byte> header = stackalloc byte[DatabaseVersionProbe.MarkedHeaderLength];
        using var file = fs.File.OpenRead(path);
        return file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length
            ? DatabaseVersionProbe.ReadHeader(header)
            : null;
    }

    /// <summary>As in <see cref="OwnSnapshotFiles.Kind.IsProvablyForeign"/>, a byte order mark decides the encoding.</summary>
    private static bool IsCompleteJson(IFileSystem fs, string path)
    {
        try
        {
            using var reader = new StreamReader(fs.File.OpenRead(path), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            using var document = JsonDocument.Parse(reader.ReadToEnd(), new JsonDocumentOptions { MaxDepth = int.MaxValue });
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// A month file or temp file in <c>prompts</c> or <c>outcomes</c>, the database with its side files, or a renamed-aside copy of
    /// it. Watermarks, markers, lock files and a leftover salt temp file are not data, and neither is somebody else's file: a copy
    /// that can be read and fails <see cref="IsOwnCopy"/> does not count. <c>insights.db</c> counts by its name and is never read
    /// here, because another thread can have it open.
    /// </summary>
    public static bool HoldsInsightsData(IFileSystem fs, string root)
    {
        if (HoldsMonthFiles(fs, fs.Path.Combine(root, OwnInsightsFiles.PromptsFolderName), OwnInsightsFiles.PromptMonth)
            || HoldsMonthFiles(fs, fs.Path.Combine(root, OwnInsightsFiles.OutcomesFolderName), OwnInsightsFiles.OutcomeMonth))
        {
            return true;
        }

        var saltFolder = fs.Path.Combine(root, OwnInsightsFiles.SaltFolderName);
        return fs.Directory.Exists(saltFolder)
            && fs.Directory.GetFiles(saltFolder)
                .Select(fs.Path.GetFileName)
                .Any(name => name!.StartsWith(OwnInsightsFiles.DatabaseFileName, StringComparison.OrdinalIgnoreCase)
                    || (name.StartsWith(OwnInsightsFiles.CorruptCopyPrefix, StringComparison.OrdinalIgnoreCase)
                        && CopyHoldsData(fs, fs.Path.Combine(saltFolder, OwnInsightsFiles.WithoutSideSuffix(name) ?? name))));
    }

    /// <summary>A side file without its main file, and a copy that cannot be read, count.</summary>
    private static bool CopyHoldsData(IFileSystem fs, string copy)
    {
        try
        {
            return !fs.File.Exists(copy) || IsOwnCopy(fs, copy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>The temp files of a salt creation in <paramref name="saltFolder"/>, without those that are somebody else's.</summary>
    public static IEnumerable<string> OwnSaltTemps(IFileSystem fs, string saltFolder) =>
        fs.Directory.Exists(saltFolder)
            ? fs.Directory.GetFiles(saltFolder).Where(path =>
                OwnInsightsFiles.SaltTemp().IsMatch(fs.Path.GetFileName(path)) && !IsForeign(fs, path, OwnInsightsFiles.Salt))
            : [];

    /// <summary>Deletes <see cref="OwnSaltTemps"/>. True when at least one went.</summary>
    public static bool DeleteSaltTemps(IFileSystem fs, ILogger logger, string saltFolder)
    {
        var deleted = false;
        foreach (var path in OwnSaltTemps(fs, saltFolder))
        {
            try
            {
                fs.File.Delete(path);
                deleted = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("A temp file of the salt could not be deleted ({ExceptionType})", ex.GetType().Name);
            }
        }

        return deleted;
    }

    private static bool HoldsMonthFiles(IFileSystem fs, string folder, OwnSnapshotFiles.Kind kind) =>
        fs.Directory.Exists(folder)
        && fs.Directory.GetFiles(folder).Any(path =>
            (OwnInsightsFiles.IsMonthFile(fs.Path.GetFileName(path)) || OwnInsightsFiles.IsMonthTempFile(fs.Path.GetFileName(path)))
            && !IsForeign(fs, path, kind));

    public static void SetAside(IFileSystem fs, ILogger logger, string path, OwnSnapshotFiles.Kind kind)
    {
        if (IsForeign(fs, path, kind))
        {
            RenameAside(fs, logger, path);
        }
    }

    /// <summary>
    /// A file under the name of a folder of the app is renamed aside, whatever it holds: the app never writes such a file. A file
    /// that cannot be renamed stays, and the move throws.
    /// </summary>
    public static void SetAsideFileAtFolder(IFileSystem fs, ILogger logger, string folder)
    {
        if (fs.File.Exists(folder))
        {
            RenameAside(fs, logger, folder);
        }
    }

    private static void RenameAside(IFileSystem fs, ILogger logger, string path)
    {
        var folder = fs.Path.GetDirectoryName(path)!;
        var name = fs.Path.GetFileName(path);
        var attempt = 1;
        string aside;
        do
        {
            aside = fs.Path.Combine(folder, OwnSnapshotFiles.AsideName(name, attempt++));
        }
        while (fs.File.Exists(aside) || fs.Directory.Exists(aside));

        if (fs.Directory.Exists(path))
        {
            fs.Directory.Move(path, aside);
        }
        else
        {
            fs.File.Move(path, aside, overwrite: false);
        }

        logger.LogInformation("A file or folder in an insights folder that was not written by this app was renamed, so that the app can use its name");
    }
}
