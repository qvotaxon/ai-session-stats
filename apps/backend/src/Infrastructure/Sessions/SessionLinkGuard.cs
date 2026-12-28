using System;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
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

    private static readonly string[] DevicePrefixes = [@"\\?\", @"\\.\", @"\??\"];
    private static readonly string[] DeviceNames = ["UNC", "GLOBALROOT", "Global", "GLOBAL??", "Device", "DosDevices", "pipe", "mailslot"];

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

    /// <summary>
    /// Follows every link on the way, parents included, by reading link texts only: false when one leads to a network or device
    /// target. No own-folder check, and a disk error is thrown.
    /// </summary>
    public bool LeadsToLocalTarget(string path)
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
        if (LocalName(target) is not { } name)
        {
            return null;
        }

        var folder = fs.Path.GetDirectoryName(link) ?? string.Empty;
        if (name.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            return name;
        }

        if (IsVolumePath(name))
        {
            // A junction to a volume reads without its prefix, like a relative link. With an entry of that name beside the link
            // the text does not say which of the two is meant.
            var beside = fs.Path.Combine(folder, name.Split('\\', '/')[0]);
            return fs.Directory.Exists(beside) || fs.File.Exists(beside) ? null : @"\\?\" + name;
        }

        var full = fs.Path.GetFullPath(name, folder);
        return fs.Path.GetPathRoot(full) is { Length: > 0 } root && isNetworkDrive(root) ? null : full;
    }

    /// <summary>A volume named by its GUID, which is always a local volume, and a path on it without <c>.</c> or <c>..</c>.</summary>
    private static bool IsVolumePath(string path)
    {
        const int start = 6;
        const int end = start + 38;
        return path.StartsWith("Volume{", StringComparison.OrdinalIgnoreCase)
            && path.Length >= end
            && Guid.TryParseExact(path.AsSpan(start, end - start), "B", out _)
            && (path.Length == end || path[end] is '\\' or '/')
            && !path.Split('\\', '/').Any(part => part is "." or "..");
    }

    /// <summary>
    /// The path part of a link text; null unless it is a drive path, a volume path, a rooted path or a relative one. Behind a device
    /// prefix only a drive letter and a volume named by its GUID are accepted. A junction to a device name reads without its prefix,
    /// so that such a text looks relative: it is refused by its first segment.
    /// </summary>
    private static string? LocalName(string target)
    {
        var text = target.Replace('/', '\\');
        if (DevicePrefixes.Any(p => text.StartsWith(p, StringComparison.Ordinal)))
        {
            var rest = target[4..];
            if (rest.Length >= 3 && char.IsAsciiLetter(rest[0]) && rest[1] == ':' && rest[2] is '\\' or '/')
            {
                return rest;
            }

            return IsVolumePath(rest) ? @"\\?\" + rest : null;
        }

        if (NetworkFolderProbe.IsNetworkName(target) || text.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return null;
        }

        var first = text.Split('\\')[0];
        var isOtherVolume = first.StartsWith("Volume{", StringComparison.OrdinalIgnoreCase) && !IsVolumePath(target);
        return DeviceNames.Contains(first, StringComparer.OrdinalIgnoreCase) || isOtherVolume ? null : target;
    }
}
