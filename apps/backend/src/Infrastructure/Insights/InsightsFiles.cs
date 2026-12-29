using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text;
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

    /// <summary>
    /// A month file or temp file in <c>prompts</c> or <c>outcomes</c>, the database with its side files, or a renamed-aside copy of
    /// it. Watermarks, markers, lock files and a leftover salt temp file are not data, and neither is somebody else's file.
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
                    || name.StartsWith(OwnInsightsFiles.CorruptCopyPrefix, StringComparison.OrdinalIgnoreCase));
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
