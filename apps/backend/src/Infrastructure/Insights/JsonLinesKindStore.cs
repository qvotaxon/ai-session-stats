using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SessionInsights.Infrastructure.Snapshots;

namespace SessionInsights.Infrastructure.Insights;

/// <summary>What one JSON-lines kind is: its folder, its lock file beside the folder, and how a row is recognised, keyed and dated.</summary>
internal sealed record JsonLinesKind<TRecord>(
    string FolderName,
    string LockFileName,
    OwnSnapshotFiles.Kind MonthFiles,
    Func<TRecord, string> Key,
    Func<TRecord, DateOnly> Day,
    Func<TRecord, bool> IsComplete)
    where TRecord : class;

internal enum MonthFileState
{
    Ok,

    /// <summary>A line carries a newer <c>schemaVersion</c>: the folder is read-only for new rows.</summary>
    Newer,

    /// <summary>The file cannot be read, or a line of it is not a row: writing of the kind pauses.</summary>
    Unreadable,
}

internal sealed record MonthFileRead<TRecord>(string Path, DateOnly FirstDay, MonthFileState State, IReadOnlyList<TRecord> Rows);

/// <summary>
/// The shared JSON-lines store of one insights kind (ADR-0021, amendment of #619): month files <c>YYYY-MM.jsonl</c> in the kind's
/// folder, written by temp file, flush and replace, with a lock file beside the folder and the user-only access rule on the folder.
/// It knows no consent: the store of the kind applies its gates. Every member but <see cref="LockedAsync{T}"/> expects the caller to
/// hold the lock. The constructor touches no file.
/// </summary>
internal sealed class JsonLinesKindStore<TRecord>(
    IFileSystem fs, ISnapshotFolderAccess access, string root, JsonLinesKind<TRecord> kind, ILogger logger)
    where TRecord : class
{
    private const int CurrentSchemaVersion = 1;
    private const int LockAttempts = 100;
    private const int SharingViolation = unchecked((int)0x80070020);
    private const int LockViolation = unchecked((int)0x80070021);
    private const string SchemaVersionName = "schemaVersion";
    private static readonly TimeSpan LockRetryDelay = TimeSpan.FromMilliseconds(100);

    private readonly SemaphoreSlim gate = new(1, 1);

    public string Folder => fs.Path.Combine(root, kind.FolderName);

    public bool FolderExists => fs.Directory.Exists(Folder);

    private string LockPath => fs.Path.Combine(root, kind.LockFileName);

    /// <summary>Runs <paramref name="action"/> inside the kind's lock, which creates the data root and the lock file.</summary>
    public async Task<T> LockedAsync<T>(Func<T> action, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var fileLock = await AcquireFileLockAsync(cancellationToken).ConfigureAwait(false);
            return action();
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>The same as <see cref="LockedAsync{T}(Func{T}, CancellationToken)"/> for an action that awaits, such as one on the consent record.</summary>
    public async Task<T> LockedAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var fileLock = await AcquireFileLockAsync(cancellationToken).ConfigureAwait(false);
            return await action().ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Deletes the app's own month files, readable or not and also newer ones, and their temp files.</summary>
    public void DeleteMonthFiles()
    {
        if (!FolderExists)
        {
            return;
        }

        foreach (var path in fs.Directory.GetFiles(Folder))
        {
            var name = fs.Path.GetFileName(path);
            if ((OwnInsightsFiles.IsMonthFile(name) || OwnInsightsFiles.IsMonthTempFile(name))
                && !InsightsFiles.IsForeign(fs, path, kind.MonthFiles))
            {
                fs.File.Delete(path);
            }
        }
    }

    /// <summary>The month files of the kind, without those that are provably somebody else's.</summary>
    public IReadOnlyList<MonthFileRead<TRecord>> Scan() =>
    [
        .. SnapshotFiles.MonthFilesIn(fs, Folder)
            .Where(path => !InsightsFiles.IsForeign(fs, path, kind.MonthFiles))
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(Read),
    ];

    /// <summary>
    /// Creates the folder and applies the access rule. False when the rule cannot be set; a folder this call created is then
    /// removed again.
    /// </summary>
    public bool EnsureFolder()
    {
        var existed = fs.Directory.Exists(Folder);
        fs.Directory.CreateDirectory(Folder);
        if (access.TryRestrictToCurrentUser(Folder))
        {
            return true;
        }

        if (!existed)
        {
            TryDeleteEmptyFolder();
        }

        return false;
    }

    /// <summary>
    /// Replaces the stored row with the same key or adds it, in every month file. A row whose day moved to another month is written
    /// to its new month before it is removed from the old one. Files that do not change are not written. The caller has checked that
    /// every month file is <see cref="MonthFileState.Ok"/> and that the folder exists.
    /// </summary>
    public void Upsert(IReadOnlyList<MonthFileRead<TRecord>> stored, IReadOnlyList<TRecord> rows)
    {
        var incoming = new Dictionary<string, TRecord>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            incoming[kind.Key(row)] = row;
        }

        var months = stored.ToDictionary(
            month => month.FirstDay,
            month => (month.Path, Lines: month.Rows.Select(Serialize).ToList(), Result: month.Rows.ToList()));
        var additions = incoming.Values.ToLookup(row => FirstOfMonth(kind.Day(row)));
        foreach (var month in additions.Select(group => group.Key).Except(months.Keys))
        {
            var name = month.ToString("yyyy-MM", CultureInfo.InvariantCulture) + ".jsonl";
            months[month] = (fs.Path.Combine(Folder, name), [], []);
        }

        var changed = new List<(string Path, bool Gains, List<string> Lines, List<string> Removed)>();
        foreach (var (month, (path, lines, result)) in months.OrderBy(m => m.Key))
        {
            var pending = additions[month].ToDictionary(kind.Key, StringComparer.Ordinal);
            var next = new List<TRecord>();
            var removed = new List<TRecord>();
            foreach (var row in result)
            {
                var key = kind.Key(row);
                if (!incoming.ContainsKey(key))
                {
                    next.Add(row);
                }
                else if (pending.Remove(key, out var replacement))
                {
                    next.Add(replacement);
                }
                else
                {
                    removed.Add(row);
                }
            }

            next.AddRange(additions[month].Where(row => pending.ContainsKey(kind.Key(row))));
            var text = next.Select(Serialize).ToList();
            if (!text.SequenceEqual(lines, StringComparer.Ordinal))
            {
                changed.Add((path, text.Except(lines, StringComparer.Ordinal).Any(), text, [.. removed.Select(Serialize)]));
            }
        }

        // Every gain first, with the rows that will move away still in place; only then the removals. So a crash leaves a row
        // twice, never not at all, also when one file both gains and loses.
        foreach (var (path, _, lines, removed) in changed.Where(c => c.Gains))
        {
            Write(path, [.. lines, .. removed]);
        }

        foreach (var (path, _, lines, _) in changed.Where(c => !c.Gains || c.Removed.Count > 0))
        {
            if (lines.Count == 0)
            {
                fs.File.Delete(path);
            }
            else
            {
                Write(path, lines);
            }
        }
    }

    private void Write(string path, List<string> lines) =>
        InsightsFiles.WriteAtomic(fs, logger, path, string.Concat(lines.Select(line => line + "\n")), kind.MonthFiles);

    /// <summary>
    /// The 12-month purge (ADR-0021, amendment of #619): a month whose days are all past <paramref name="cutoff"/> is deleted; in the
    /// boundary month the lines with a day before the cut-off go and every other line stays byte for byte. A line without a readable
    /// day counts as the first day of its month. An unreadable file is deleted once the first day of its month is past retention.
    /// Temp files hold rows too and go. It reads no transcript, no salt and no watermark, and logs counts only.
    /// </summary>
    public void Purge(DateOnly cutoff)
    {
        if (!FolderExists)
        {
            return;
        }

        var files = 0;
        var lines = 0;
        foreach (var path in fs.Directory.GetFiles(Folder))
        {
            var name = fs.Path.GetFileName(path);
            var isTemp = OwnInsightsFiles.IsMonthTempFile(name);
            if ((!isTemp && !OwnInsightsFiles.IsMonthFile(name)) || InsightsFiles.IsForeign(fs, path, kind.MonthFiles))
            {
                continue;
            }

            try
            {
                if (isTemp || IsAllPast(name, cutoff))
                {
                    fs.File.Delete(path);
                    files++;
                }
                else
                {
                    lines += PurgeBoundary(path, name, cutoff, ref files);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("A file past retention could not be removed ({ExceptionType}); the next purge tries again", ex.GetType().Name);
            }
        }

        // Only after a delete of ours: an empty folder that the purge did not empty may be somebody else's.
        if (files > 0)
        {
            TryDeleteEmptyFolder();
        }

        if (files > 0 || lines > 0)
        {
            logger.LogInformation("Retention removed {Files} files and {Lines} rows", files, lines);
        }
    }

    public void TryDeleteEmptyFolder()
    {
        try
        {
            if (FolderExists && !fs.Directory.EnumerateFileSystemEntries(Folder).Any())
            {
                fs.Directory.Delete(Folder);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("An empty insights folder could not be removed ({ExceptionType})", ex.GetType().Name);
        }
    }

    private static DateOnly FirstOfMonth(DateOnly day) => new(day.Year, day.Month, 1);

    private static DateOnly MonthOf(string fileName) =>
        DateOnly.ParseExact(fileName[..7], "yyyy-MM", CultureInfo.InvariantCulture);

    private static bool IsAllPast(string fileName, DateOnly cutoff) => MonthOf(fileName).AddMonths(1) <= cutoff;

    private int PurgeBoundary(string path, string name, DateOnly cutoff, ref int files)
    {
        var month = MonthOf(name);
        if (month >= cutoff)
        {
            return 0;
        }

        byte[] bytes;
        try
        {
            bytes = fs.File.ReadAllBytes(path);
        }
        catch (IOException ex) when (ex.HResult is SharingViolation or LockViolation)
        {
            // In use for a moment: rows still within retention must not go with it. The next purge tries again.
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            fs.File.Delete(path);
            files++;
            return 0;
        }

        // An unreadable file has no dates to trust: its first day is past retention, so all of it goes.
        // Judged from the bytes already read: a second open could meet a lock and take a readable file for a broken one.
        if (Parse(path, LinesOf(bytes)).State == MonthFileState.Unreadable)
        {
            fs.File.Delete(path);
            files++;
            return 0;
        }

        using var kept = new MemoryStream(bytes.Length);
        var removed = 0;
        var holdsRows = false;
        for (var start = 0; start < bytes.Length;)
        {
            var newline = Array.IndexOf(bytes, (byte)'\n', start);
            var end = newline < 0 ? bytes.Length : newline + 1;
            var line = Encoding.UTF8.GetString(bytes, start, end - start);
            var blank = string.IsNullOrWhiteSpace(line);
            if (!blank && DayOf(line, month) < cutoff)
            {
                removed++;
            }
            else
            {
                kept.Write(bytes, start, end - start);
                holdsRows |= !blank;
            }

            start = end;
        }

        if (removed == 0)
        {
            return 0;
        }

        if (holdsRows)
        {
            InsightsFiles.WriteAtomic(fs, logger, path, kept.ToArray(), kind.MonthFiles);
        }
        else
        {
            fs.File.Delete(path);
            files++;
        }

        return removed;
    }

    /// <summary>The <c>day</c> of a line of any schema version, or <paramref name="month"/> (its first day) when it has none.</summary>
    private static DateOnly DayOf(string line, DateOnly month)
    {
        try
        {
            using var document = JsonDocument.Parse(line.TrimStart('\uFEFF'));
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("day", out var value)
                && value.ValueKind == JsonValueKind.String
                && DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                    ? day
                    : month;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return month;
        }
    }

    private static string Serialize(TRecord record)
    {
        var row = JsonSerializer.SerializeToNode(record, SnapshotJson.Options)!.AsObject();
        row[SchemaVersionName] = CurrentSchemaVersion;
        return row.ToJsonString(SnapshotJson.Options);
    }

    private MonthFileRead<TRecord> Read(string path)
    {
        string[] lines;
        try
        {
            lines = fs.File.ReadAllLines(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(path, MonthOf(fs.Path.GetFileName(path)), MonthFileState.Unreadable, []);
        }

        return Parse(path, lines);
    }

    private static List<string> LinesOf(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes));
        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            lines.Add(line);
        }

        return lines;
    }

    private MonthFileRead<TRecord> Parse(string path, IEnumerable<string> lines)
    {
        var month = MonthOf(fs.Path.GetFileName(path));
        var rows = new List<TRecord>();
        var broken = false;
        foreach (var line in lines.Where(l => !string.IsNullOrWhiteSpace(l)))
        {
            try
            {
                var row = JsonNode.Parse(line)!.AsObject();
                var version = (int)row[SchemaVersionName]!;
                if (version > CurrentSchemaVersion)
                {
                    return new(path, month, MonthFileState.Newer, []);
                }

                var record = row.Deserialize<TRecord>(SnapshotJson.Options);
                if (version < CurrentSchemaVersion || record is null || !kind.IsComplete(record))
                {
                    broken = true;
                    continue;
                }

                rows.Add(record);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentException or NullReferenceException)
            {
                broken = true;
            }
        }

        return new(path, month, broken ? MonthFileState.Unreadable : MonthFileState.Ok, rows);
    }

    private async Task<Stream> AcquireFileLockAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                fs.Directory.CreateDirectory(root);
                return fs.FileStream.New(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Delete);
            }
            catch (DirectoryNotFoundException) when (attempt < LockAttempts)
            {
                logger.LogDebug("The data folder was removed while taking a lock; trying again");
            }
            catch (IOException) when (attempt < LockAttempts)
            {
                logger.LogDebug("The lock is held elsewhere; trying again");
                await Task.Delay(LockRetryDelay, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
