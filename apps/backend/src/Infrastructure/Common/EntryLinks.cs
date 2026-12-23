using System;
using System.IO;
using System.IO.Abstractions;

namespace SessionInsights.Infrastructure.Common;

/// <summary>Whether an entry leads somewhere else, and where a path really is.</summary>
internal interface IEntryLinks
{
    bool IsLink(string path);

    /// <summary>The path with every link followed, or that of the nearest folder above it that exists; null when it cannot be read.</summary>
    string? FinalPath(string path);
}

/// <summary>
/// An entry is a link when it has a link target, or when it is a reparse folder whose final path is not directly below the final path of
/// its parent. The second part catches a mounted volume and lets a synchronised (OneDrive) folder pass. What cannot be read is a link.
/// </summary>
internal sealed class EntryLinks(IFileSystem fs, Func<string, string?>? finalPath = null) : IEntryLinks
{
    public bool IsLink(string path)
    {
        try
        {
            var attributes = fs.File.GetAttributes(path);
            var isFolder = attributes.HasFlag(FileAttributes.Directory);
            IFileSystemInfo info = isFolder ? fs.DirectoryInfo.New(path) : fs.FileInfo.New(path);
            if (info.LinkTarget is not null)
            {
                return true;
            }

            return isFolder && attributes.HasFlag(FileAttributes.ReparsePoint) && !IsDirectlyBelowItsParent(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    public string? FinalPath(string path)
    {
        if (finalPath is not null)
        {
            return finalPath(path);
        }

        return OperatingSystem.IsWindows() ? NetworkFolderProbe.FinalPathOfNearest(fs.Path.GetFullPath(path)) : null;
    }

    private bool IsDirectlyBelowItsParent(string path) =>
        FinalPath(path) is { } real
        && FinalPath(fs.Path.GetDirectoryName(path)!) is { } parent
        && string.Equals(
            fs.Path.GetDirectoryName(real), fs.Path.TrimEndingDirectorySeparator(parent), StringComparison.OrdinalIgnoreCase);
}
