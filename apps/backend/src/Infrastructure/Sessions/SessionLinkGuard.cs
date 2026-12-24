using System;
using System.IO;
using System.IO.Abstractions;
using System.Security;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Common;

namespace SessionInsights.Infrastructure.Sessions;

/// <summary>
/// Whether an entry below a session folder may be read (#659). An entry that is not a link costs one attribute read. A link is first
/// followed by its own target text, so that a network target is refused without being opened, and is then judged by the own-folder
/// check. Fail closed, and nothing is logged here.
/// </summary>
internal sealed class SessionLinkGuard(IFileSystem fs, Func<string, OwnFolderResult> check, Func<string, bool> isNetworkDrive)
{
    private const int MaxLinks = 32;

    public static SessionLinkGuard OnDisk(IFileSystem fs) =>
        new(fs, OwnFolderProbe.Check, root => new DriveInfo(root).DriveType == DriveType.Network);

    /// <summary>True for an entry that is no link, is not there, or is a link whose target does not raise the own-folder flag.</summary>
    public bool Allows(string path)
    {
        try
        {
            if (LinkTarget(path) is null)
            {
                return true;
            }

            return LeadsToLocalTarget(path) && !OwnFolderRules.RaisesFlag(check(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or SecurityException)
        {
            return false;
        }
    }

    /// <summary>The target text of the entry when it is a link; null for any other entry and when nothing is there.</summary>
    private string? LinkTarget(string path)
    {
        FileAttributes attributes;
        try
        {
            attributes = fs.File.GetAttributes(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }

        if (!attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            return null;
        }

        return attributes.HasFlag(FileAttributes.Directory)
            ? fs.DirectoryInfo.New(path).LinkTarget
            : fs.FileInfo.New(path).LinkTarget;
    }

    /// <summary>Follows every link on the way, parents included, by reading link texts only.</summary>
    private bool LeadsToLocalTarget(string path)
    {
        var current = fs.Path.GetFullPath(path);
        for (var links = 0; links < MaxLinks; links++)
        {
            if (FirstLink(current) is not var (link, target, below))
            {
                return true;
            }

            if (Resolve(link, target) is not { } resolved)
            {
                return false;
            }

            current = below.Length == 0 ? resolved : fs.Path.Combine(resolved, below);
        }

        return false;
    }

    private (string Link, string Target, string Below)? FirstLink(string path)
    {
        var current = fs.Path.GetPathRoot(path) ?? string.Empty;
        var parts = path[current.Length..].Split(
            [fs.Path.DirectorySeparatorChar, fs.Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            current = fs.Path.Combine(current, parts[i]);
            if (LinkTarget(current) is { } target)
            {
                return (current, target, string.Join(fs.Path.DirectorySeparatorChar, parts[(i + 1)..]));
            }
        }

        return null;
    }

    /// <summary>The full path a link text names; null for a network or device target.</summary>
    private string? Resolve(string link, string target)
    {
        var name = target.StartsWith(@"\\?\", StringComparison.Ordinal) || target.StartsWith(@"\??\", StringComparison.Ordinal)
            ? target[4..]
            : target;
        if (NetworkFolderProbe.IsNetworkName(target) || name.StartsWith(@"\\", StringComparison.Ordinal)
            || name.StartsWith("Volume{", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var full = fs.Path.GetFullPath(fs.Path.Combine(fs.Path.GetDirectoryName(link) ?? string.Empty, name));
        return fs.Path.GetPathRoot(full) is { Length: > 0 } root && isNetworkDrive(root) ? null : full;
    }
}
