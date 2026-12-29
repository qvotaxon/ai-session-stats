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

    private static readonly string[] SideSuffixes =
        [OwnInsightsFiles.WalSuffix, OwnInsightsFiles.ShmSuffix, OwnInsightsFiles.JournalSuffix];

    private string DatabasePath => In(OwnInsightsFiles.DatabaseFileName);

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
            if (latest is not null)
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
