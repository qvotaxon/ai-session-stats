using System;
using System.IO;
using System.IO.Abstractions;
using System.Security;
using SessionInsights.Application.Sessions;
using SessionInsights.Domain.Sessions;

namespace SessionInsights.Infrastructure.Sessions;

/// <summary>
/// Reads git's own metadata to find the repository of a folder, without starting git: whether folders and <c>HEAD</c> exist, the
/// <c>.git</c> file and <c>commondir</c>, nothing else. Nothing is logged. A <c>.git</c> that leads nowhere is skipped and the
/// search goes on upwards; one that is refused or cannot be read ends the search, because naming a parent could be wrong.
/// </summary>
internal sealed class RepositoryResolver(IFileSystem fs, SessionLinkGuard links) : IRepositoryResolver
{
    private const int MaxMetadataBytes = 64 * 1024;
    private const string LinkPrefix = "gitdir: ";

    public RepositoryIdentity? Resolve(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return null;
        }

        string start;
        try
        {
            if (!fs.Path.IsPathFullyQualified(folder))
            {
                return null;
            }

            start = Normalize(folder);
            if (!fs.Directory.Exists(start))
            {
                return null;
            }
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            return null;
        }

        try
        {
            var sessionRoot = RootOf(start);
            for (var current = start; current is not null; current = fs.Path.GetDirectoryName(current))
            {
                if (CommonDirectoryAt(current, sessionRoot) is { } common)
                {
                    return new RepositoryIdentity(common, isRepository: true);
                }
            }
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            // The folder is there, the repository around it is not known.
        }

        return new RepositoryIdentity(start, isRepository: false);
    }

    private static bool IsUnreadable(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or SecurityException;

    /// <summary>The git common directory named by the <c>.git</c> of this folder; null when there is none or it leads nowhere.</summary>
    private string? CommonDirectoryAt(string folder, string sessionRoot)
    {
        var dotGit = fs.Path.Combine(folder, ".git");
        if (AttributesOf(dotGit) is not { } attributes)
        {
            return null;
        }

        var gitDirectory = dotGit;
        if (!attributes.HasFlag(FileAttributes.Directory))
        {
            if (FirstLine(dotGit) is not { } line || !line.StartsWith(LinkPrefix, StringComparison.Ordinal)
                || line.Length == LinkPrefix.Length)
            {
                return null;
            }

            gitDirectory = Follow(folder, line[LinkPrefix.Length..], sessionRoot);
        }

        if (AttributesOf(fs.Path.Combine(gitDirectory, "HEAD")) is not { } head || head.HasFlag(FileAttributes.Directory))
        {
            return null;
        }

        var commonFile = fs.Path.Combine(gitDirectory, "commondir");
        if (AttributesOf(commonFile) is null)
        {
            return Normalize(gitDirectory);
        }

        if (FirstLine(commonFile) is not { Length: > 0 } target)
        {
            return null;
        }

        var common = Follow(gitDirectory, target, sessionRoot);
        return AttributesOf(common) is { } found && found.HasFlag(FileAttributes.Directory) ? common : null;
    }

    /// <summary>
    /// Null when nothing is there. Any other failure is thrown, so that an entry that cannot be read is not taken as absent. Every
    /// entry is asked for here before it is read, so this is also where a link to another computer, on the entry or on the way to
    /// it, is refused.
    /// </summary>
    private FileAttributes? AttributesOf(string path)
    {
        if (!links.LeadsToLocalTarget(path))
        {
            throw new UnauthorizedAccessException("A link to another computer is not followed.");
        }

        try
        {
            return fs.File.GetAttributes(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>The first line of a small metadata file without its line ending; null when the file is empty or too large.</summary>
    private string? FirstLine(string path)
    {
        // The length of the opened stream: that of a file link itself says nothing about what is read.
        using var stream = fs.File.OpenRead(path);
        if (stream.Length > MaxMetadataBytes)
        {
            return null;
        }

        using var reader = new StreamReader(stream);
        return reader.ReadLine();
    }

    /// <summary>
    /// The full path of a <c>gitdir:</c> or <c>commondir</c> target, taken from <paramref name="from"/> when relative. A target
    /// written as a network or device path is refused without being opened, unless it is on the same share as the session's folder:
    /// a <c>.git</c> file from a downloaded archive must not make the app contact another computer. A mapped drive letter written
    /// in the target is not recognised here. The raw text is checked first, because making a path full can already touch the disk
    /// or the network (8.3 names).
    /// </summary>
    private string Follow(string from, string target, string sessionRoot)
    {
        Refuse(target, sessionRoot);
        var full = Normalize(fs.Path.Combine(from, target));
        Refuse(full, sessionRoot);
        return full;
    }

    private void Refuse(string path, string sessionRoot)
    {
        var name = path.Replace('/', '\\');
        var remoteOrDevice = name.StartsWith(@"\\", StringComparison.Ordinal) || name.StartsWith(@"\??\", StringComparison.Ordinal);
        if (remoteOrDevice && !string.Equals(RootOf(name), sessionRoot, StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("A git link to another computer is not followed.");
        }
    }

    private string RootOf(string path) => (fs.Path.GetPathRoot(path) ?? string.Empty).Replace('/', '\\').TrimEnd('\\');

    private string Normalize(string path) => fs.Path.TrimEndingDirectorySeparator(fs.Path.GetFullPath(path));
}
