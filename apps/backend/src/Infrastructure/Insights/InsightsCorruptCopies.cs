using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using Microsoft.Extensions.Logging;

namespace SessionInsights.Infrastructure.Insights;

/// <summary>A database that was renamed aside as corrupt, by its bare name and the time of the rename.</summary>
internal sealed record InsightsCopy(string Name, DateTimeOffset RenamedAt);

/// <summary>
/// The renaming aside of a corrupt <c>insights.db</c> with its side files, and the copies it leaves (ADR-0021, amendment of #619).
/// The <c>renamed</c> notice is written first: without it nothing is moved. A caller holds the lock of the database and has cleared
/// the connection pools.
/// </summary>
internal sealed class InsightsCorruptCopies(IFileSystem fs, string folder, InsightsNotices notices, TimeProvider time, ILogger logger)
{
    private const string TimeFormat = "yyyyMMdd'T'HHmmss'Z'";
    private const string Extension = ".db";

    private static IReadOnlyList<string> SideSuffixes => OwnInsightsFiles.SideSuffixes;

    private string DatabasePath => In(OwnInsightsFiles.DatabaseFileName);

    /// <summary>The names of the copies on disk that a <c>renamed</c> notice names; none when the notices cannot be read.</summary>
    public IReadOnlySet<string> Noticed()
    {
        try
        {
            var named = notices.List().Where(n => n.Event == InsightsNoticeEvent.Renamed).Select(n => n.File)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            return List().Select(copy => copy.Name).Where(named.Contains).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warn("read the notices", ex);
            return new HashSet<string>();
        }
    }

    /// <summary>
    /// Deletes each copy of <paramref name="noticed"/> that is the app's own (<see cref="InsightsFiles.IsOwnCopy"/>), with its side
    /// files and one <c>deleted</c> notice, which is written first. Any other one is kept and logged by its bare name. A copy that
    /// cannot be read or deleted is tried again at the next run. Side files that a stopped delete left go too: the <c>deleted</c>
    /// notice of their copy proves that the app removed the main file.
    /// </summary>
    public void Purge(IReadOnlySet<string> noticed)
    {
        if (!fs.Directory.Exists(folder))
        {
            return;
        }

        foreach (var name in List().Select(copy => copy.Name).Where(noticed.Contains))
        {
            try
            {
                if (!InsightsFiles.IsOwnCopy(fs, In(name)))
                {
                    logger.LogWarning("A renamed-aside database {File} was kept: it may be another program's file", name);
                    continue;
                }

                if (!notices.List().Any(n => n.Event == InsightsNoticeEvent.Deleted
                    && string.Equals(n.File, name, StringComparison.OrdinalIgnoreCase)))
                {
                    notices.Record(InsightsNoticeEvent.Deleted, name);
                }

                Delete(name);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("A renamed-aside database {File} could not be deleted ({ExceptionType})", name, ex.GetType().Name);
            }
        }

        foreach (var name in DeletedCopies())
        {
            // One by one, so that a file that stays in use does not stop the others.
            try
            {
                if (!fs.File.Exists(In(name)))
                {
                    Delete(name);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Warn("delete what is left of a renamed database", ex);
            }
        }
    }

    /// <summary>
    /// The delete by the user: every copy that is the app's own, with its side files, and the side files of a copy whose main file is
    /// gone. The open renames are then acknowledged, so that a new database can be made. A file that cannot be read or deleted does
    /// not stop the others, and fails the delete at the end.
    /// </summary>
    public void DeleteAll()
    {
        if (!fs.Directory.Exists(folder))
        {
            return;
        }

        var names = fs.Directory.GetFiles(folder)
            .Select(path => fs.Path.GetFileName(path))
            .Select(name => OwnInsightsFiles.WithoutSideSuffix(name) ?? name)
            .Where(IsCopy)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var failed = false;
        foreach (var name in names)
        {
            try
            {
                if (fs.File.Exists(In(name)) && !InsightsFiles.IsOwnCopy(fs, In(name)))
                {
                    continue;
                }

                if (!notices.List().Any(n => n.Event == InsightsNoticeEvent.Deleted
                    && string.Equals(n.File, name, StringComparison.OrdinalIgnoreCase)))
                {
                    notices.Record(InsightsNoticeEvent.Deleted, name);
                }

                Delete(name);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("A renamed-aside database {File} could not be deleted ({ExceptionType})", name, ex.GetType().Name);
                failed = true;
            }
        }

        NoticeUnnoticedCopies();
        notices.AcknowledgeRenames();
        if (failed)
        {
            throw new IOException("A renamed-aside database could not be deleted.");
        }
    }

    /// <summary>The bare names of the database and the copies that are on disk and are not the app's own.</summary>
    public IReadOnlyList<string> Kept()
    {
        if (!fs.Directory.Exists(folder))
        {
            return [];
        }

        return
        [
            .. fs.Directory.GetFiles(folder)
                .Select(path => fs.Path.GetFileName(path))
                .Where(name => string.Equals(name, OwnInsightsFiles.DatabaseFileName, StringComparison.OrdinalIgnoreCase) || IsCopy(name))
                .Where(name => !InsightsFiles.IsOwnCopy(fs, In(name)))
                .Order(StringComparer.Ordinal),
        ];
    }

    private List<string> DeletedCopies()
    {
        try
        {
            return [.. notices.List().Where(n => n.Event == InsightsNoticeEvent.Deleted && IsCopy(n.File)).Select(n => n.File)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warn("read the notices", ex);
            return [];
        }
    }

    /// <summary>See <see cref="InsightsDatabase.HoldsOwnData"/>. A side file without its main file counts.</summary>
    public bool HoldsOwnData()
    {
        try
        {
            return fs.Directory.GetFiles(folder).Select(path => fs.Path.GetFileName(path)).Any(name =>
            {
                var main = OwnInsightsFiles.WithoutSideSuffix(name) ?? name;
                if (!string.Equals(main, OwnInsightsFiles.DatabaseFileName, StringComparison.OrdinalIgnoreCase) && !IsCopy(main))
                {
                    return false;
                }

                var path = In(main);
                return !fs.File.Exists(path) || fs.FileInfo.New(path).Length == 0 ? name != main : InsightsFiles.IsOwnCopy(fs, path);
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warn("look at the databases", ex);
            return true;
        }
    }

    private void Delete(string copy)
    {
        foreach (var suffix in SideSuffixes.Prepend(string.Empty))
        {
            fs.File.Delete(In(copy + suffix));
        }
    }

    /// <summary>
    /// True while the user has not acknowledged a rename, while a copy on disk has no notice at all, or while either cannot be read:
    /// no new database is made then.
    /// </summary>
    public bool AwaitsUser()
    {
        try
        {
            var renamed = notices.List().Where(n => n.Event == InsightsNoticeEvent.Renamed).ToList();
            var named = renamed.Select(n => n.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return renamed.Any(n => n.AcknowledgedAt is null) || List().Any(copy => !named.Contains(copy.Name));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warn("read the notices", ex);
            return true;
        }
    }

    /// <summary>
    /// Renames the database aside and gives the new name, or nothing when the notice or the move failed. A move that stops halfway is
    /// finished by <see cref="FinishInterruptedRename"/>.
    /// </summary>
    public string? RenameAside()
    {
        try
        {
            var name = FreeName();
            notices.RecordRename(name);
            fs.File.Move(DatabasePath, In(name), overwrite: false);
            MoveSideFiles(name);
            return name;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warn("rename the database aside", ex);
            return null;
        }
    }

    /// <summary>
    /// Moves a side file that still lies beside a missing database to the copy of the latest rename, so that a new database does not
    /// make SQLite delete it. Without a <c>renamed</c> notice for an existing copy the file is left alone.
    /// </summary>
    public void FinishInterruptedRename()
    {
        try
        {
            if (fs.File.Exists(DatabasePath) || !SideSuffixes.Any(suffix => fs.File.Exists(DatabasePath + suffix)))
            {
                return;
            }

            var latest = notices.List()
                .Where(n => n.Event == InsightsNoticeEvent.Renamed && IsCopy(n.File) && fs.File.Exists(In(n.File)))
                .MaxBy(n => n.RecordedAt);
            // The latest one is tested, and never an older one in its place. A side file beside another program's file would make
            // that file look like ours to a purge, so the -wal that is still to be moved does not count here.
            if (latest is not null && InsightsFiles.IsOwnCopy(fs, In(latest.File)))
            {
                MoveSideFiles(latest.File);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warn("finish an interrupted rename", ex);
        }
    }

    /// <summary>Gives a copy that no <c>renamed</c> notice names one now.</summary>
    public void NoticeUnnoticedCopies()
    {
        try
        {
            var copies = List();
            if (copies.Count == 0)
            {
                return;
            }

            var named = notices.List().Where(n => n.Event == InsightsNoticeEvent.Renamed).Select(n => n.File)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var copy in copies.Where(c => !named.Contains(c.Name)))
            {
                notices.Record(InsightsNoticeEvent.Renamed, copy.Name);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warn("record a notice for a renamed database", ex);
        }
    }

    /// <summary>The copies on disk, oldest first. The time is the one in the name.</summary>
    public IReadOnlyList<InsightsCopy> List()
    {
        if (!fs.Directory.Exists(folder))
        {
            return [];
        }

        var copies = new List<InsightsCopy>();
        foreach (var name in fs.Directory.GetFiles(folder).Select(path => fs.Path.GetFileName(path)).Where(IsCopy))
        {
            if (DateTimeOffset.TryParseExact(
                name.AsSpan(OwnInsightsFiles.CorruptCopyPrefix.Length, 16), TimeFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var at))
            {
                copies.Add(new(name, at));
            }
        }

        return [.. copies.OrderBy(c => c.RenamedAt).ThenBy(c => c.Name.Length).ThenBy(c => c.Name, StringComparer.Ordinal)];
    }

    /// <summary>The name of a copy itself, not of one of its side files.</summary>
    private static bool IsCopy(string name) =>
        OwnInsightsFiles.CorruptCopy().IsMatch(name) && name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    private string In(string name) => fs.Path.Combine(folder, name);

    private string FreeName()
    {
        var stamp = time.GetUtcNow().UtcDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture);
        var name = OwnInsightsFiles.CorruptCopyPrefix + stamp + Extension;
        for (var number = 1; IsTaken(name); number++)
        {
            name = string.Create(CultureInfo.InvariantCulture, $"{OwnInsightsFiles.CorruptCopyPrefix}{stamp}-{number}{Extension}");
        }

        return name;
    }

    private bool IsTaken(string name) =>
        SideSuffixes.Prepend(string.Empty).Any(suffix => fs.File.Exists(In(name + suffix)) || fs.Directory.Exists(In(name + suffix)));

    private void MoveSideFiles(string copy)
    {
        foreach (var suffix in SideSuffixes)
        {
            if (fs.File.Exists(DatabasePath + suffix) && !fs.File.Exists(In(copy + suffix)))
            {
                fs.File.Move(DatabasePath + suffix, In(copy + suffix), overwrite: false);
            }
        }
    }

    private void Warn(string work, Exception ex) =>
        logger.LogWarning("The insights store could not {Work} ({ExceptionType})", work, ex.GetType().Name);
}
