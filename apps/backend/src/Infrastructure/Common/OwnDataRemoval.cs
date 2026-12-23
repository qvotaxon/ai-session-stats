using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Security;
using SessionInsights.Application.Common;

namespace SessionInsights.Infrastructure.Common;

internal enum OwnDataRemovalOutcome
{
    NotConfigured,
    Removed,
    Incomplete,
    Unreachable,
}

/// <param name="Outcome">What happened.</param>
/// <param name="Folder">The configured folder; null when none is configured.</param>
/// <param name="Left">The names that stayed and should have gone, relative to <paramref name="Folder"/>.</param>
internal sealed record OwnDataRemovalResult(OwnDataRemovalOutcome Outcome, string? Folder, IReadOnlyList<string> Left);

/// <summary>
/// Removes, at uninstall, the files Session Insights made in a data root the user configured (issue #597). The one rule: a file goes only
/// when its whole name matches and, where <see cref="OwnDataPlan"/> asks for it, its content is ours. In doubt it stays and is named.
/// Everything is decided before the first delete. The configured folder itself is never deleted, and no link is followed below it.
/// </summary>
internal sealed class OwnDataRemoval(
    IFileSystem fs, SessionInsightsOptions options, string defaultFolder, IEntryLinks links, Action<TimeSpan> wait)
{
    private const int Retries = 5;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(1);

    private enum Attempt
    {
        Done,
        Failed,
        Link,
    }

    public OwnDataRemovalResult Run()
    {
        var configured = options.DataRoot;
        if (string.IsNullOrWhiteSpace(configured))
        {
            return NotConfigured();
        }

        try
        {
            var root = fs.Path.GetFullPath(configured);
            if (IsInDefaultFolder(root))
            {
                return IsLostBehindALink(root) ? Unreachable(configured) : NotConfigured();
            }

            return fs.Path.IsPathFullyQualified(configured) ? Remove(root) : Unreachable(configured);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Unreachable(configured);
        }
    }

    private static OwnDataRemovalResult NotConfigured() => new(OwnDataRemovalOutcome.NotConfigured, null, []);

    private static OwnDataRemovalResult Unreachable(string folder) => new(OwnDataRemovalOutcome.Unreachable, folder, []);

    /// <summary>
    /// By name, and then by where the folder really is: a junction below the default folder that leads elsewhere counts as configured,
    /// because Setup removes the junction and not its target.
    /// </summary>
    private bool IsInDefaultFolder(string root)
    {
        if (!IsSameOrBelow(root, fs.Path.GetFullPath(defaultFolder)))
        {
            return false;
        }

        var real = links.FinalPath(root);
        var realDefault = links.FinalPath(defaultFolder);
        return real is null || realDefault is null || IsSameOrBelow(real, realDefault);
    }

    /// <summary>
    /// A junction between the default folder and the root whose target was moved or disconnected: its final path reads as inside the
    /// default folder, and the data is still at the target.
    /// </summary>
    private bool IsLostBehindALink(string root)
    {
        var folder = fs.Path.TrimEndingDirectorySeparator(root);
        if (!IsLinkOnTheWay(folder, fs.Path.TrimEndingDirectorySeparator(fs.Path.GetFullPath(defaultFolder))))
        {
            return false;
        }

        try
        {
            fs.Directory.GetFileSystemEntries(folder);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return true;
        }
    }

    private bool IsSameOrBelow(string path, string folder) =>
        WithSeparator(path).StartsWith(WithSeparator(folder), StringComparison.OrdinalIgnoreCase);

    private string WithSeparator(string path) =>
        fs.Path.EndsInDirectorySeparator(path) ? path : path + fs.Path.DirectorySeparatorChar;

    private OwnDataRemovalResult Remove(string root)
    {
        // Never Directory.Exists for the root: it also answers false when access is denied.
        string[] entries;
        try
        {
            entries = fs.Directory.GetFileSystemEntries(root);
        }
        catch (DirectoryNotFoundException)
        {
            // A junction on the way whose target was moved or disconnected also reads as not found, and the data is still there.
            return DriveExists(root) && !IsLinkOnTheWay(root, fs.Path.GetPathRoot(root)!)
                ? new(OwnDataRemovalOutcome.Removed, root, [])
                : Unreachable(root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return Unreachable(root);
        }

        var plan = Decide(root, entries);
        var deleted = Delete(plan, root, plan.Files, (file, _) => TryDeleteFile(file));

        var folders = new HashSet<string>(plan.EmptyFolders, StringComparer.OrdinalIgnoreCase);
        foreach (var file in deleted)
        {
            for (var folder = fs.Path.GetDirectoryName(file)!; folder.Length > root.Length; folder = fs.Path.GetDirectoryName(folder)!)
            {
                folders.Add(folder);
            }
        }

        // The deepest first, so that a parent is empty when its turn comes. All together, so that the retries are five for all of them.
        Delete(plan, root, [.. folders.OrderByDescending(f => f.Length)], TryDeleteFolder);

        var left = plan.Left.Order(StringComparer.OrdinalIgnoreCase).ToList();
        return new(left.Count == 0 ? OwnDataRemovalOutcome.Removed : OwnDataRemovalOutcome.Incomplete, root, left);
    }

    /// <summary>
    /// Decides again, all files together, while a file is in use: at most five times, one second apart. A verdict that was read is kept,
    /// so a file that can be read is read once, and nothing is deleted before the last decision.
    /// </summary>
    private OwnDataPlan Decide(string root, IReadOnlyList<string> entries)
    {
        var content = new OwnDataContent(fs);
        for (var retry = 0; ; retry++)
        {
            var plan = new OwnDataPlan(fs, links, root, content);
            plan.Decide(entries);
            if (!content.HasFilesInUse || retry == Retries)
            {
                return plan;
            }

            wait(RetryDelay);
            content.TryFilesInUseAgain();
        }
    }

    private bool DriveExists(string root)
    {
        try
        {
            fs.Directory.GetFileSystemEntries(fs.Path.GetPathRoot(root)!);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Deletes, and tries what failed again, all together, at most five times, one second apart. Returns what is gone. The attempt is
    /// told what failed earlier in the same pass.
    /// </summary>
    private List<string> Delete(
        OwnDataPlan plan, string root, IReadOnlyList<string> paths, Func<string, IReadOnlyList<string>, Attempt> attempt)
    {
        var done = new List<string>();
        var pending = paths;
        for (var retry = 0; pending.Count > 0; retry++)
        {
            var failed = new List<string>();
            foreach (var path in pending)
            {
                // The link test again, just before the delete, on the entry and on every folder between it and the root.
                switch (IsLinkOnTheWay(path, root) ? Attempt.Link : attempt(path, failed))
                {
                    case Attempt.Done:
                        done.Add(path);
                        break;
                    case Attempt.Link:
                        plan.Leave(path);
                        break;
                    default:
                        failed.Add(path);
                        break;
                }
            }

            pending = failed;
            if (retry == Retries)
            {
                break;
            }

            if (pending.Count > 0)
            {
                wait(RetryDelay);
            }
        }

        // A folder that only waited for one below it is not named: the one below it is.
        foreach (var path in pending.Where(p => !pending.Any(other => other != p && IsSameOrBelow(other, p))))
        {
            plan.Leave(path);
        }

        return done;
    }

    private bool IsLinkOnTheWay(string path, string root)
    {
        for (var current = path; current.Length > root.Length; current = fs.Path.GetDirectoryName(current)!)
        {
            if (links.IsLink(current))
            {
                return true;
            }
        }

        return false;
    }

    private Attempt TryDeleteFile(string path)
    {
        try
        {
            fs.File.Delete(path);
            return Attempt.Done;
        }
        catch (DirectoryNotFoundException)
        {
            return Attempt.Done;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Attempt.Failed;
        }
    }

    /// <summary>A folder goes only when it is empty, and never recursively. One that is not empty stays without being a failure.</summary>
    private Attempt TryDeleteFolder(string path, IReadOnlyList<string> failed)
    {
        try
        {
            if (fs.Directory.GetFileSystemEntries(path).Length > 0)
            {
                return failed.Any(below => IsSameOrBelow(below, path)) ? Attempt.Failed : Attempt.Done;
            }

            fs.Directory.Delete(path);
            return Attempt.Done;
        }
        catch (DirectoryNotFoundException)
        {
            return Attempt.Done;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Attempt.Failed;
        }
    }
}
