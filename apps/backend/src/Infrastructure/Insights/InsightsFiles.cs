using System;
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
    public static bool TryCreateRestrictedFolder(IFileSystem fs, ISnapshotFolderAccess access, string folder)
    {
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

    public static void SetAside(IFileSystem fs, ILogger logger, string path, OwnSnapshotFiles.Kind kind)
    {
        if (!IsForeign(fs, path, kind))
        {
            return;
        }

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
