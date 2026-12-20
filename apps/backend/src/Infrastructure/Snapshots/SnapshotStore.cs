using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Infrastructure.Snapshots;

/// <summary>
/// The store of ADR-0008 under <c>DataRoot\snapshots\</c>: month files <c>YYYY-MM.jsonl</c>, name files <c>names\YYYY-MM.jsonl</c>,
/// the month index <c>index.json</c>, <c>salt.json</c>, <c>cleared.json</c> and <c>replace-pending.json</c>; beside the folder
/// <c>snapshots.lock</c>. Every write is temp, flush and replace, and every <c>.tmp</c> lives inside the folder it belongs to, so a
/// Clear or a withdrawal deletes it with the rest. A write creates nothing without consent, and the constructor touches no file. A Clear on an existing folder may
/// write <c>cleared.json</c> and take the lock, because ADR-0008 does not make the Clear depend on consent; on a root without the
/// folder it creates nothing.
/// </summary>
/// <remarks>
/// Write order inside one upsert: the index first with the new entries added (an entry without a row is harmless, a row without an
/// entry would not be found again), then the month and name files, then the index again without the entries of deleted slices.
/// </remarks>
internal sealed class SnapshotStore : ISnapshotStore
{
    private const string FolderName = "snapshots";
    private const string NamesFolderName = "names";
    private const string SaltFileName = "salt.json";
    private const string ClearedFileName = "cleared.json";
    private const string IndexFileName = "index.json";
    private const string PendingFileName = "replace-pending.json";
    private const string LockFileName = "snapshots.lock";
    private const string ClearMarkerFileName = "snapshots.clear-pending";
    private const string WritingPhase = "writing";
    private const string DeletingPhase = "deleting";
    private const int CurrentSchemaVersion = 1;
    private const int LockAttempts = 100;

    private static readonly TimeSpan LockRetryDelay = TimeSpan.FromMilliseconds(100);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly IFileSystem fs;
    private readonly IConsentGate consent;
    private readonly ISnapshotFolderAccess access;
    private readonly ILogger<SnapshotStore> logger;
    private readonly string root;
    private readonly SemaphoreSlim gate = new(1, 1);
    private bool folderReady;

    public SnapshotStore(IFileSystem fs, IOptions<SessionInsightsOptions> options, IConsentGate consent, ISnapshotFolderAccess access, ILogger<SnapshotStore> logger)
    {
        this.fs = fs;
        this.consent = consent;
        this.access = access;
        this.logger = logger;
        root = options.Value.ResolveDataRoot();
    }

    private enum FileState
    {
        Missing,
        Ok,
        Unreadable,
    }

    private string Folder => fs.Path.Combine(root, FolderName);

    private string NamesFolder => fs.Path.Combine(Folder, NamesFolderName);

    private string LockPath => fs.Path.Combine(root, LockFileName);

    private string ClearMarkerPath => fs.Path.Combine(root, ClearMarkerFileName);

    private string SaltPath => fs.Path.Combine(Folder, SaltFileName);

    private string ClearedPath => fs.Path.Combine(Folder, ClearedFileName);

    private string IndexPath => fs.Path.Combine(Folder, IndexFileName);

    private string PendingPath => fs.Path.Combine(Folder, PendingFileName);

    public Task<SnapshotStoreResult> RecoverAsync(CancellationToken cancellationToken) => throw new NotImplementedException();

    public Task<SnapshotRead> ReadAsync(CancellationToken cancellationToken) => throw new NotImplementedException();

    public async Task<SnapshotUpsertResult> UpsertAsync(
        IReadOnlyList<ContributionRecord> contributions,
        IReadOnlyList<NameRecord> names,
        IReadOnlyList<SessionRead> sessionsRead,
        DateTimeOffset builtAt,
        CancellationToken cancellationToken) =>
        new(await UpsertOldAsync(contributions, names, builtAt, cancellationToken).ConfigureAwait(false), []);

    private async Task<SnapshotStoreResult> UpsertOldAsync(
        IReadOnlyList<ContributionRecord> contributions,
        IReadOnlyList<NameRecord> names,
        DateTimeOffset builtAt,
        CancellationToken cancellationToken)
    {
        // The fast path: a user who never gave consent costs no lock and no file.
        if (!consent.IsGiven(ConsentKinds.UsageHistory))
        {
            return SnapshotStoreResult.NoConsent;
        }

        // The state is read again inside the store's gate, before the lock file is touched: a withdrawal that was queued before this
        // write has deleted the folder and the lock, and this write must not bring either back.
        return await LockedAsync(
            () => Upsert(contributions, names, builtAt, consent.IsGiven(ConsentKinds.AgentNames)),
            cancellationToken,
            guard: () => !consent.IsGiven(ConsentKinds.UsageHistory)
                ? SnapshotStoreResult.NoConsent
                : fs.Directory.Exists(Folder) ? null : SnapshotStoreResult.SaltMissing).ConfigureAwait(false);
    }

    public async Task<ProjectHasher?> GetProjectHasherAsync(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return ReadSalt(out var hasher) == FileState.Ok ? hasher : null;
        }
        finally
        {
            gate.Release();
        }
    }

    public Task<GrantSaltResult> CreateSaltForGrantAsync(GrantFacts facts, CancellationToken cancellationToken) =>
        LockedAsync(
            () =>
            {
                // Only a clean slate gets a salt: a first grant (no give or withdraw answer, no aside consent file) or a grant after a
                // withdrawal. Anything left over means a lost record or an unfinished withdrawal, and a new salt would split every
                // project's history.
                var clean = !fs.File.Exists(SaltPath)
                    && !fs.File.Exists(IndexPath)
                    && !fs.File.Exists(ClearedPath)
                    && !MonthFiles().Any();
                var firstGrant = !facts.HasGiveOrWithdrawAnswer && !facts.ConsentFileRenamedAsideExists;
                var afterWithdrawal = facts.HasGiveOrWithdrawAnswer && facts.LatestGiveOrWithdrawIsWithdraw;
                if (!clean || !(firstGrant || afterWithdrawal))
                {
                    return GrantSaltResult.NotCreated;
                }

                if (!EnsureFolder())
                {
                    return GrantSaltResult.FolderNotRestricted;
                }

                var file = new SaltFile
                {
                    SaltId = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)),
                    Salt = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
                    SchemaVersion = CurrentSchemaVersion,
                };
                WriteAtomic(SaltPath, SnapshotJson.Serialize(file));
                return GrantSaltResult.Created;
            },
            cancellationToken);

    public Task<SnapshotStoreResult> ClearAsync(DateTimeOffset clearedAt, CancellationToken cancellationToken) =>
        LockedAsync(
            () =>
            {
                // Neither the watermark nor the deletes depend on the access rule: the watermark holds a time only, and an erase must
                // not be refused because the rule cannot be re-applied. The Clear says so in its result.
                var restricted = EnsureFolder();

                // The later time always wins, so a repeated Clear never moves the watermark back. It is durable before the first delete.
                var existing = ReadFile<ClearedFile>(ClearedPath, out var stored);
                var at = existing == FileState.Ok && stored!.ClearedAt > clearedAt ? stored.ClearedAt : clearedAt;
                WriteAtomic(ClearedPath, SnapshotJson.Serialize(new ClearedFile { ClearedAt = at, SchemaVersion = CurrentSchemaVersion }));

                foreach (var file in fs.Directory.GetFiles(Folder))
                {
                    var name = fs.Path.GetFileName(file);
                    if (name is not (SaltFileName or ClearedFileName))
                    {
                        fs.File.Delete(file);
                    }
                }

                foreach (var directory in fs.Directory.GetDirectories(Folder))
                {
                    fs.Directory.Delete(directory, recursive: true);
                }

                return restricted ? SnapshotStoreResult.Written : SnapshotStoreResult.ClearedWithoutAccessRule;
            },
            cancellationToken,
            // Without a snapshots folder there is nothing to clear, and a Clear must not create the folder, the lock or cleared.json:
            // a cleared.json would make the next first grant look like a grant after a lost record.
            guard: () => fs.Directory.Exists(Folder) ? null : SnapshotStoreResult.Written);

    public async Task DeleteNamesAsync(CancellationToken cancellationToken) =>
        await LockedAsync(
            () =>
            {
                fs.Directory.Delete(NamesFolder, recursive: true);
                return true;
            },
            cancellationToken,
            guard: () => fs.Directory.Exists(NamesFolder) ? null : true).ConfigureAwait(false);

    public async Task DeleteHistoryAsync(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!fs.Directory.Exists(Folder) && !fs.File.Exists(LockPath) && !fs.File.Exists(ClearMarkerPath))
            {
                return;
            }

            using var fileLock = await AcquireFileLockAsync(cancellationToken).ConfigureAwait(false);
            if (fs.Directory.Exists(Folder))
            {
                fs.Directory.Delete(Folder, recursive: true);
            }

            if (fs.File.Exists(ClearMarkerPath))
            {
                fs.File.Delete(ClearMarkerPath);
            }

            // The lock file is deleted while this store still holds it: it is opened with FileShare.Delete for that reason.
            fs.File.Delete(LockPath);
            folderReady = false;
        }
        finally
        {
            gate.Release();
        }
    }

    private static string MonthOf(DateOnly day) => day.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    private static string NameKey(NameRecord name) => string.Join('\u001f', name.ContributionId, name.Kind, name.Name);

    private static string? GroupOf(ContributionRecord row) =>
        row.IsSessionTotal || row.FileKey is null ? null : ContributionId.FileGroupKey(row.Source, row.SessionId, row.FileKey);

    private static T? Max<T>(T? a, T? b)
        where T : struct, IComparable<T> =>
        a is null ? b : b is null ? a : a.Value.CompareTo(b.Value) >= 0 ? a : b;

    /// <summary>
    /// A complete read replaces the stored row, lower values included; its day stays the stored one (fixed at first write). An
    /// incomplete read never lowers a value and never downgrades the harness evidence.
    /// </summary>
    private static ContributionRecord Reconcile(ContributionRecord stored, ContributionRecord incoming)
    {
        if (incoming.ReadKind == ReadKind.Complete)
        {
            return incoming with { Day = stored.Day };
        }

        var strongerEvidence = incoming.HarnessEvidence > stored.HarnessEvidence;
        var merged = stored with
        {
            InputTokens = Max(stored.InputTokens, incoming.InputTokens),
            OutputTokens = Max(stored.OutputTokens, incoming.OutputTokens),
            CacheReadTokens = Max(stored.CacheReadTokens, incoming.CacheReadTokens),
            CacheWriteTokens = Max(stored.CacheWriteTokens, incoming.CacheWriteTokens),
            ReasoningTokens = Max(stored.ReasoningTokens, incoming.ReasoningTokens),
            CostUsd = Max(stored.CostUsd, incoming.CostUsd),
            CostPremiumRequests = Max(stored.CostPremiumRequests, incoming.CostPremiumRequests),
            CostNanoAiu = Max(stored.CostNanoAiu, incoming.CostNanoAiu),
            ToolCalls = Max(stored.ToolCalls, incoming.ToolCalls),
            ToolFailures = Max(stored.ToolFailures, incoming.ToolFailures),
            SkillInvocations = Max(stored.SkillInvocations, incoming.SkillInvocations),
            SubagentInvocations = Max(stored.SubagentInvocations, incoming.SubagentInvocations),
            Hooks = Max(stored.Hooks, incoming.Hooks),
            HookFailures = Max(stored.HookFailures, incoming.HookFailures),
            PermissionDenials = Max(stored.PermissionDenials, incoming.PermissionDenials),
            UserTurns = Max(stored.UserTurns, incoming.UserTurns),
            AssistantTurns = Max(stored.AssistantTurns, incoming.AssistantTurns),
            SubagentAssistantTurns = Max(stored.SubagentAssistantTurns, incoming.SubagentAssistantTurns),
            Requests = Max(stored.Requests, incoming.Requests),
            CostLabel = stored.CostLabel ?? incoming.CostLabel,
            CliVersion = stored.CliVersion ?? incoming.CliVersion,
            HarnessEvidence = strongerEvidence ? incoming.HarnessEvidence : stored.HarnessEvidence,
            HarnessVersion = strongerEvidence ? incoming.HarnessVersion : stored.HarnessVersion ?? incoming.HarnessVersion,
        };

        // ADR-0008 (2026-12-19): "The row's revision provenance records which kind of read wrote it". A row whose values an
        // incomplete read raised was written by that read, so it is incomplete; a read that changed nothing leaves the kind alone.
        return merged == stored ? stored : merged with { ReadKind = ReadKind.Incomplete };
    }

    private SnapshotStoreResult Upsert(IReadOnlyList<ContributionRecord> contributions, IReadOnlyList<NameRecord> names, DateTimeOffset builtAt, bool writeNames)
    {
        if (!EnsureFolder())
        {
            return SnapshotStoreResult.FolderNotRestricted;
        }

        var saltState = ReadSalt(out var hasher);
        if (saltState != FileState.Ok)
        {
            return saltState == FileState.Missing ? SnapshotStoreResult.SaltMissing : SnapshotStoreResult.SaltUnreadable;
        }

        if (ReadFile<ClearedFile>(ClearedPath, out var cleared) == FileState.Unreadable)
        {
            return SnapshotStoreResult.WatermarkUnreadable;
        }

        if (cleared is not null && builtAt < cleared.ClearedAt)
        {
            return SnapshotStoreResult.BatchBuiltBeforeClear;
        }

        if (contributions.Any(c => !string.Equals(c.SaltId, hasher!.SaltId, StringComparison.Ordinal)))
        {
            return SnapshotStoreResult.SaltMismatch;
        }

        // A slice without a file key could never have its stale copies replaced, which double counts: the batch is refused.
        if (contributions.Any(c => !c.IsSessionTotal && c.FileKey is null))
        {
            return SnapshotStoreResult.SliceWithoutFileKey;
        }

        // Recovery deletes stale slices, so it runs only when writing is not paused (lost salt, unreadable watermark, refused batch).
        Recover();

        if (!TryReadIndex(out var index))
        {
            return SnapshotStoreResult.IndexUnreadable;
        }

        var work = new Work();
        var batch = new Dictionary<string, ContributionRecord>(StringComparer.Ordinal);
        foreach (var row in contributions)
        {
            batch[row.ContributionId] = row;
        }

        var indexChanged = false;
        foreach (var row in batch.Values)
        {
            index.Entries.TryGetValue(row.ContributionId, out var entry);
            var month = entry?.Month ?? MonthOf(row.Day);
            var group = GroupOf(row) ?? entry?.Group;
            var rows = Rows(work, month);
            var incoming = row with { FileKey = null };
            if (rows.TryGetValue(row.ContributionId, out var stored))
            {
                var next = Reconcile(stored, incoming);
                if (next != stored)
                {
                    rows[row.ContributionId] = next;
                    work.DirtyMonths.Add(month);
                }
            }
            else
            {
                rows[row.ContributionId] = incoming;
                work.DirtyMonths.Add(month);
            }

            if (entry is null || entry.Group != group)
            {
                index.Entries[row.ContributionId] = new IndexEntry(month, group);
                indexChanged = true;
            }
        }

        if (writeNames)
        {
            ReconcileNames(work, index, batch, names);
        }

        var (staleInOneMonth, staleAcrossMonths) = FindStaleSlices(index, batch);
        RemoveSlices(work, index, staleInOneMonth);

        // The index first, with the new entries and the old ones: an entry without a row is harmless.
        if (staleAcrossMonths.Count > 0)
        {
            WritePending(WritingPhase, staleAcrossMonths);
        }

        if (indexChanged)
        {
            WriteIndex(index);
        }

        FlushWork(work);

        foreach (var id in staleInOneMonth)
        {
            index.Entries.Remove(id);
        }

        if (staleInOneMonth.Count > 0)
        {
            WriteIndex(index);
        }

        if (staleAcrossMonths.Count > 0)
        {
            WritePending(DeletingPhase, staleAcrossMonths);
            DeleteSlices(staleAcrossMonths);
            fs.File.Delete(PendingPath);
        }

        return SnapshotStoreResult.Written;
    }

    /// <summary>
    /// The stale slices of the files that a complete read of a present file brought: stored slices of the same file group that the
    /// read did not produce. Those whose file group lives in one month are replaced by one atomic rewrite of that month; the
    /// others go through the marker protocol. A group with an incomplete row never deletes.
    /// </summary>
    private static (List<string> InOneMonth, List<string> AcrossMonths) FindStaleSlices(IndexFile index, Dictionary<string, ContributionRecord> batch)
    {
        var inOneMonth = new List<string>();
        var acrossMonths = new List<string>();
        var groups = batch.Values
            .Where(r => GroupOf(r) is not null)
            .GroupBy(r => GroupOf(r)!, StringComparer.Ordinal)
            .Where(g => g.All(r => r.ReadKind == ReadKind.Complete))
            .ToDictionary(g => g.Key, g => g.Select(r => r.ContributionId).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        if (groups.Count == 0)
        {
            return (inOneMonth, acrossMonths);
        }

        var stale = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (id, entry) in index.Entries)
        {
            if (entry.Group is not null && groups.TryGetValue(entry.Group, out var produced) && !produced.Contains(id))
            {
                if (!stale.TryGetValue(entry.Group, out var list))
                {
                    stale[entry.Group] = list = [];
                }

                list.Add(id);
            }
        }

        foreach (var (group, ids) in stale)
        {
            var months = ids.Select(id => index.Entries[id].Month).Concat(groups[group].Select(id => index.Entries[id].Month)).ToHashSet(StringComparer.Ordinal);
            (months.Count == 1 ? inOneMonth : acrossMonths).AddRange(ids);
        }

        return (inOneMonth, acrossMonths);
    }

    private void ReconcileNames(Work work, IndexFile index, Dictionary<string, ContributionRecord> batch, IReadOnlyList<NameRecord> names)
    {
        var bySlice = names.Where(n => batch.ContainsKey(n.ContributionId)).ToLookup(n => n.ContributionId, StringComparer.Ordinal);
        foreach (var month in batch.Values.GroupBy(r => index.Entries[r.ContributionId].Month))
        {
            var rows = NameRows(work, month.Key);
            var complete = month.Where(r => r.ReadKind == ReadKind.Complete).Select(r => r.ContributionId).ToHashSet(StringComparer.Ordinal);
            var replaced = rows.Where(kv => complete.Contains(kv.Value.ContributionId)).Select(kv => kv.Key).ToList();
            foreach (var key in replaced)
            {
                rows.Remove(key);
            }

            if (replaced.Count > 0)
            {
                work.DirtyNameMonths.Add(month.Key);
            }

            foreach (var name in month.SelectMany(r => bySlice[r.ContributionId]))
            {
                var key = NameKey(name);
                var next = rows.TryGetValue(key, out var existing) ? name with { Count = Math.Max(existing.Count, name.Count) } : name;
                if (existing != next)
                {
                    rows[key] = next;
                    work.DirtyNameMonths.Add(month.Key);
                }
            }
        }
    }

    private void RemoveSlices(Work work, IndexFile index, IReadOnlyCollection<string> ids)
    {
        foreach (var month in ids.Where(index.Entries.ContainsKey).GroupBy(id => index.Entries[id].Month))
        {
            var set = month.ToHashSet(StringComparer.Ordinal);
            var rows = Rows(work, month.Key);
            if (set.Count(rows.Remove) > 0)
            {
                work.DirtyMonths.Add(month.Key);
            }

            var names = NameRows(work, month.Key);
            var stale = names.Where(kv => set.Contains(kv.Value.ContributionId)).Select(kv => kv.Key).ToList();
            foreach (var key in stale)
            {
                names.Remove(key);
            }

            if (stale.Count > 0)
            {
                work.DirtyNameMonths.Add(month.Key);
            }
        }
    }

    /// <summary>Deletes the given slices and their name rows from the month files, then their index entries (rows first, so no row is left without an entry).</summary>
    private bool DeleteSlices(IReadOnlyCollection<string> ids)
    {
        if (!TryReadIndex(out var index))
        {
            logger.LogWarning("The month index cannot be read; the stale slices are kept");
            return false;
        }

        var work = new Work();
        RemoveSlices(work, index, ids);
        FlushWork(work);
        foreach (var id in ids)
        {
            index.Entries.Remove(id);
        }

        WriteIndex(index);
        return true;
    }

    private void FlushWork(Work work)
    {
        foreach (var month in work.DirtyMonths)
        {
            WriteLines(MonthPath(month), work.Months[month].Values.Select(r => SnapshotJson.Serialize(r)));
        }

        foreach (var month in work.DirtyNameMonths)
        {
            fs.Directory.CreateDirectory(NamesFolder);
            WriteLines(NamesPath(month), work.NameMonths[month].Values.Select(n => SnapshotJson.Serialize(n)));
        }
    }

    /// <summary>At the start of every locked write: removes leftover temp files and finishes or drops an interrupted cross-month replacement.</summary>
    private void Recover()
    {
        DeleteTempFiles(Folder);
        DeleteTempFiles(NamesFolder);
        var state = ReadFile<PendingFile>(PendingPath, out var pending);
        if (state == FileState.Missing)
        {
            return;
        }

        // Phase deleting: the new slices are written, so the stale ones are deleted now. Phase writing, or a marker that cannot be
        // read: it is dropped and the stale slices stay, which at worst double counts until the next complete read.
        if (state == FileState.Ok && pending!.Phase == DeletingPhase && !DeleteSlices(pending.StaleIds))
        {
            return;
        }

        fs.File.Delete(PendingPath);
    }

    private void DeleteTempFiles(string folder)
    {
        if (!fs.Directory.Exists(folder))
        {
            return;
        }

        foreach (var file in fs.Directory.GetFiles(folder, "*.tmp"))
        {
            try
            {
                fs.File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("A leftover temp file could not be deleted ({ExceptionType})", ex.GetType().Name);
            }
        }
    }

    private bool EnsureFolder()
    {
        if (folderReady)
        {
            return true;
        }

        var existed = fs.Directory.Exists(Folder);
        if (!existed)
        {
            fs.Directory.CreateDirectory(Folder);
        }

        if (access.TryRestrictToCurrentUser(Folder))
        {
            folderReady = true;
            return true;
        }

        if (!existed)
        {
            try
            {
                fs.Directory.Delete(Folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("The snapshots folder could not be removed again ({ExceptionType})", ex.GetType().Name);
            }
        }

        logger.LogWarning("The user-only access rule of the snapshots folder could not be set; nothing is written");
        return false;
    }

    /// <summary>
    /// Runs <paramref name="action"/> under the in-process gate and the file lock. <paramref name="guard"/> runs under the gate before
    /// the lock file is opened; a non-null result ends the call there, so a call that no longer applies creates nothing.
    /// </summary>
    private async Task<T> LockedAsync<T>(Func<T> action, CancellationToken cancellationToken, Func<T?>? guard = null)
        where T : struct
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (guard?.Invoke() is { } stopped)
            {
                return stopped;
            }

            using var fileLock = await AcquireFileLockAsync(cancellationToken).ConfigureAwait(false);
            return action();
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// The exclusive <c>snapshots.lock</c> beside the folder. Opened with <c>FileShare.Delete</c> only, so that no other process can
    /// open it, while the store itself can still delete it during a withdrawal.
    /// </summary>
    private async Task<Stream> AcquireFileLockAsync(CancellationToken cancellationToken)
    {
        fs.Directory.CreateDirectory(root);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return fs.FileStream.New(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Delete);
            }
            catch (IOException) when (attempt < LockAttempts)
            {
                logger.LogDebug("The store lock is held elsewhere; trying again");
                await Task.Delay(LockRetryDelay, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private IEnumerable<string> MonthFiles() =>
        fs.Directory.Exists(Folder) ? fs.Directory.GetFiles(Folder, "*.jsonl") : [];

    private string MonthPath(string month) => fs.Path.Combine(Folder, month + ".jsonl");

    private string NamesPath(string month) => fs.Path.Combine(NamesFolder, month + ".jsonl");

    private FileState ReadFile<T>(string path, out T? value)
        where T : class
    {
        value = null;
        if (!fs.File.Exists(path))
        {
            return FileState.Missing;
        }

        try
        {
            return SnapshotJson.TryRead(fs.File.ReadAllText(path), out value) ? FileState.Ok : FileState.Unreadable;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return FileState.Unreadable;
        }
    }

    private FileState ReadSalt(out ProjectHasher? hasher)
    {
        hasher = null;
        var state = ReadFile<SaltFile>(SaltPath, out var file);
        if (state != FileState.Ok)
        {
            return state;
        }

        if (string.IsNullOrEmpty(file!.SaltId) || string.IsNullOrEmpty(file.Salt))
        {
            return FileState.Unreadable;
        }

        try
        {
            hasher = new ProjectHasher(file.SaltId, Convert.FromBase64String(file.Salt));
            return FileState.Ok;
        }
        catch (FormatException)
        {
            return FileState.Unreadable;
        }
    }

    /// <summary>A missing index is empty only while no month file exists; with month files and no index, nothing can be found again, so writing pauses.</summary>
    private bool TryReadIndex(out IndexFile index)
    {
        switch (ReadFile<IndexFile>(IndexPath, out var file))
        {
            case FileState.Ok when file!.Entries is not null && file.Entries.Values.All(e => !string.IsNullOrEmpty(e.Month)):
                index = file;
                return true;
            case FileState.Missing when !MonthFiles().Any():
                index = new IndexFile();
                return true;
            default:
                index = new IndexFile();
                return false;
        }
    }

    private void WriteIndex(IndexFile index) => WriteAtomic(IndexPath, SnapshotJson.Serialize(index));

    private void WritePending(string phase, IReadOnlyCollection<string> staleIds) =>
        WriteAtomic(PendingPath, SnapshotJson.Serialize(new PendingFile { Phase = phase, StaleIds = [.. staleIds], SchemaVersion = CurrentSchemaVersion }));

    private Dictionary<string, ContributionRecord> Rows(Work work, string month)
    {
        if (work.Months.TryGetValue(month, out var rows))
        {
            return rows;
        }

        rows = new Dictionary<string, ContributionRecord>(StringComparer.Ordinal);
        var path = MonthPath(month);
        if (fs.File.Exists(path))
        {
            var lineNumber = 0;
            foreach (var line in fs.File.ReadAllLines(path))
            {
                lineNumber++;
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                if (SnapshotJson.TryParse(line, out ContributionRecord? row))
                {
                    rows[row!.ContributionId] = row;
                }
                else
                {
                    logger.LogWarning("Skipped a malformed line {LineNumber} in the month file of {Month}", lineNumber, month);
                }
            }
        }

        work.Months[month] = rows;
        return rows;
    }

    private Dictionary<string, NameRecord> NameRows(Work work, string month)
    {
        if (work.NameMonths.TryGetValue(month, out var rows))
        {
            return rows;
        }

        rows = new Dictionary<string, NameRecord>(StringComparer.Ordinal);
        var path = NamesPath(month);
        if (fs.File.Exists(path))
        {
            var lineNumber = 0;
            foreach (var line in fs.File.ReadAllLines(path))
            {
                lineNumber++;
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                if (SnapshotJson.TryParse(line, out NameRecord? row))
                {
                    rows[NameKey(row!)] = row!;
                }
                else
                {
                    logger.LogWarning("Skipped a malformed line {LineNumber} in the name file of {Month}", lineNumber, month);
                }
            }
        }

        work.NameMonths[month] = rows;
        return rows;
    }

    /// <summary>One file as lines. A file without lines is deleted, so an emptied month leaves no file behind.</summary>
    private void WriteLines(string path, IEnumerable<string> lines)
    {
        var text = string.Concat(lines.Select(l => l + "\n"));
        if (text.Length == 0)
        {
            if (fs.File.Exists(path))
            {
                fs.File.Delete(path);
            }

            return;
        }

        WriteAtomic(path, text);
    }

    /// <summary>Temp, flush to disk, replace. The temp file sits beside the target, so it is inside <c>snapshots/</c> or <c>snapshots/names/</c>; a failure leaves the previous file intact.</summary>
    private void WriteAtomic(string path, string text)
    {
        var temp = path + ".tmp";
        using (var stream = fs.FileStream.New(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(Utf8.GetBytes(text));
            stream.Flush(flushToDisk: true);
        }

        fs.File.Move(temp, path, overwrite: true);
    }

    private sealed class Work
    {
        public Dictionary<string, Dictionary<string, ContributionRecord>> Months { get; } = new(StringComparer.Ordinal);

        public HashSet<string> DirtyMonths { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, Dictionary<string, NameRecord>> NameMonths { get; } = new(StringComparer.Ordinal);

        public HashSet<string> DirtyNameMonths { get; } = new(StringComparer.Ordinal);
    }

    private sealed record SaltFile
    {
        public required string SaltId { get; init; }

        public required string Salt { get; init; }

        public int SchemaVersion { get; init; }
    }

    private sealed record ClearedFile
    {
        public required DateTimeOffset ClearedAt { get; init; }

        public int SchemaVersion { get; init; }
    }

    private sealed record PendingFile
    {
        public required string Phase { get; init; }

        public required List<string> StaleIds { get; init; }

        public int SchemaVersion { get; init; }
    }

    private sealed record IndexEntry(string Month, string? Group);

    private sealed class IndexFile
    {
        public int SchemaVersion { get; set; } = CurrentSchemaVersion;

        public Dictionary<string, IndexEntry> Entries { get; set; } = new(StringComparer.Ordinal);
    }
}
