using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Runtime.ExceptionServices;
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
/// the month index <c>index.json</c>, <c>salt.json</c>, <c>cleared.json</c> and the journal <c>write-pending.json</c>; beside the folder
/// <c>snapshots.lock</c>. Every write is temp, flush and replace, and every <c>.tmp</c> lives inside the folder it belongs to, so a
/// Clear or a withdrawal deletes it with the rest. A write creates nothing without consent, and the constructor touches no file. A Clear on an existing folder may
/// write <c>cleared.json</c> and take the lock, because ADR-0008 does not make the Clear depend on consent; on a root without the
/// folder it creates nothing.
/// </summary>
/// <remarks>
/// Write order inside one upsert (ADR-0008, amendment of #580): the index with the old and the new entries, the journal with the
/// after-image of everything the write changes, the month and name files, the index again without the deleted entries and with the
/// file lists of the sessions written, and the journal is deleted. The last three steps are the roll-forward of the journal, which
/// recovery runs again after a crash, so a write is never half done for a reader or for the next write.
/// </remarks>
internal sealed class SnapshotStore : ISnapshotStore
{
    private const string FolderName = SnapshotFiles.FolderName;
    private const string NamesFolderName = SnapshotFiles.NamesFolderName;
    private const string SaltFileName = SnapshotFiles.SaltFileName;
    private const string ClearedFileName = SnapshotFiles.ClearedFileName;
    private const string IndexFileName = SnapshotFiles.IndexFileName;
    private const string JournalFileName = SnapshotFiles.JournalFileName;
    private const string LockFileName = SnapshotFiles.LockFileName;
    private const string ClearMarkerFileName = SnapshotFiles.ClearMarkerFileName;
    private const int CurrentSchemaVersion = 1;
    private const int LockAttempts = 100;

    private static readonly TimeSpan LockRetryDelay = TimeSpan.FromMilliseconds(100);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly IFileSystem fs;
    private readonly IConsentGate consent;
    private readonly ISnapshotFolderAccess access;
    private readonly IContributionIdBuilder ids;
    private readonly ILogger<SnapshotStore> logger;
    private readonly string root;
    private readonly SemaphoreSlim gate = new(1, 1);
    private bool folderReady;

    // True until the index has been checked against the month files by recovery, and again from the moment a write starts until it is done.
    private bool needsRecovery = true;

    public SnapshotStore(IFileSystem fs, IOptions<SessionInsightsOptions> options, IConsentGate consent, ISnapshotFolderAccess access, IContributionIdBuilder ids, ILogger<SnapshotStore> logger)
    {
        this.fs = fs;
        this.consent = consent;
        this.access = access;
        this.ids = ids;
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

    private string ClearMarkerTempPath => ClearMarkerPath + ".tmp";

    private string ReplacePendingPath => fs.Path.Combine(Folder, OwnSnapshotFiles.ReplacePendingFileName);

    private string SaltPath => fs.Path.Combine(Folder, SaltFileName);

    private string ClearedPath => fs.Path.Combine(Folder, ClearedFileName);

    private string IndexPath => fs.Path.Combine(Folder, IndexFileName);

    private string JournalPath => fs.Path.Combine(Folder, JournalFileName);

    private string JournalTempPath => JournalPath + ".tmp";

    public async Task<SnapshotUpsertResult> UpsertAsync(
        IReadOnlyList<ContributionRecord> contributions,
        IReadOnlyList<NameRecord> names,
        IReadOnlyList<SessionRead> sessionsRead,
        DateTimeOffset builtAt,
        CancellationToken cancellationToken)
    {
        // The fast path: a user who never gave consent costs no lock and no file.
        if (!consent.IsGiven(ConsentKinds.UsageHistory))
        {
            return Refused(SnapshotStoreResult.NoConsent);
        }

        // The state is read again inside the store's gate, before the lock file is touched: a withdrawal that was queued before this
        // write has deleted the folder and the lock, and this write must not bring either back.
        return await LockedRefAsync(
            () => Upsert(contributions, names, sessionsRead, builtAt, consent.IsGiven(ConsentKinds.AgentNames)),
            cancellationToken,
            guard: () => !consent.IsGiven(ConsentKinds.UsageHistory)
                ? Refused(SnapshotStoreResult.NoConsent)
                : fs.Directory.Exists(Folder) ? null : Refused(SnapshotStoreResult.SaltMissing)).ConfigureAwait(false);
    }

    public Task<SnapshotStoreResult> RecoverAsync(CancellationToken cancellationToken) =>
        LockedAsync(
            RecoverLocked,
            cancellationToken,
            // Recovery runs only while usage-history is given; without a folder there is nothing to recover and nothing is created.
            guard: () => !consent.IsGiven(ConsentKinds.UsageHistory)
                ? SnapshotStoreResult.NoConsent
                : fs.Directory.Exists(Folder) ? null : SnapshotStoreResult.Written);

    public Task<SnapshotRead> ReadAsync(CancellationToken cancellationToken) =>
        LockedRefAsync(Read, cancellationToken, guard: () => fs.Directory.Exists(Folder) ? null : new SnapshotRead([], [], SnapshotHealth.Ok));

    public Task<ClearedAtRead> ReadClearedAtAsync(CancellationToken cancellationToken) =>
        LockedRefAsync(
            () => ReadFile<ClearedFile>(ClearedPath, out var cleared) switch
            {
                FileState.Ok => new ClearedAtRead(ClearedAtState.Ok, cleared!.ClearedAt),
                FileState.Unreadable => new ClearedAtRead(ClearedAtState.Unreadable, null),
                _ => new ClearedAtRead(ClearedAtState.Missing, null),
            },
            cancellationToken,
            guard: () => fs.Directory.Exists(Folder) ? null : new ClearedAtRead(ClearedAtState.Missing, null));

    public Task<ClearMarkerRead> ReadClearMarkerAsync(CancellationToken cancellationToken) =>
        LockedRefAsync(
            ReadClearMarkerLocked,
            cancellationToken,
            // Not "no snapshots folder": the marker is beside the folder and can exist without it.
            guard: () => fs.File.Exists(ClearMarkerPath) ? null : new ClearMarkerRead(ClearMarkerState.Missing, null));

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
        LockedAsync(() => CreateSaltLocked(facts), cancellationToken);

    private GrantSaltResult CreateSaltLocked(GrantFacts facts)
    {
        // Only a clean slate gets a salt: a first grant (no give or withdraw answer, no aside consent file) or a grant after a
        // withdrawal. Anything of ours left over means a lost record or an unfinished withdrawal, and a new salt would split every
        // project's history.
        var clean = !HoldsOwnFile(SaltPath)
            && !HoldsOwnFile(IndexPath)
            && !HoldsOwnFile(ClearedPath)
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

        WriteNewSalt();
        return GrantSaltResult.Created;
    }

    private void WriteNewSalt() =>
        WriteAtomic(
            SaltPath,
            SnapshotJson.Serialize(new SaltFile
            {
                SaltId = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)),
                Salt = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
                SchemaVersion = CurrentSchemaVersion,
            }));

    /// <summary>
    /// The user's action "start a new project key" (ADR-0008, "The salt"): a new salt while <c>usage-history</c> is given and the salt is
    /// missing. It deletes nothing. Both watermark copies are kept first: <c>cleared.json</c> is written from the record's Clear time when
    /// it is missing and raised to it when that is strictly later, never lowered, so the next pass never back-fills before an earlier
    /// Clear that a copy still holds. The salt comes last: a crash in between leaves a paused store with the copy durable, and a retry
    /// finishes.
    /// </summary>
    private NewProjectKeyResult StartNewProjectKeyLocked(DateTimeOffset? consentClearedAt)
    {
        if (!consent.IsGiven(ConsentKinds.UsageHistory))
        {
            return NewProjectKeyResult.NotGiven;
        }

        // A Clear that began and did not finish pauses the store; the next start finishes it, and a new salt must not be written next to it.
        if (fs.File.Exists(ClearMarkerPath))
        {
            return NewProjectKeyResult.ClearPending;
        }

        var saltState = ReadSalt(out _);
        if (saltState != FileState.Missing)
        {
            return saltState == FileState.Ok ? NewProjectKeyResult.SaltPresent : NewProjectKeyResult.SaltUnreadable;
        }

        var clearedState = ReadFile<ClearedFile>(ClearedPath, out var stored);
        if (clearedState == FileState.Unreadable)
        {
            return NewProjectKeyResult.WatermarkUnreadable;
        }

        // The folder may have been removed by hand while this instance still trusts its cache: look at the folder, and apply the access rule, again.
        folderReady = false;
        if (!EnsureFolder())
        {
            return NewProjectKeyResult.FolderNotRestricted;
        }

        if (consentClearedAt is { } recordTime && (clearedState == FileState.Missing || recordTime > stored!.ClearedAt))
        {
            WriteAtomic(ClearedPath, SnapshotJson.Serialize(new ClearedFile { ClearedAt = recordTime, SchemaVersion = CurrentSchemaVersion }));
        }

        WriteNewSalt();
        return NewProjectKeyResult.Created;
    }

    public Task<SnapshotStoreResult> ClearAsync(DateTimeOffset clearedAt, CancellationToken cancellationToken) =>
        LockedAsync(
            () => ClearLocked(clearedAt),
            cancellationToken,
            // Without a snapshots folder there is nothing to clear, and a Clear must not create the folder, the lock or cleared.json:
            // a cleared.json would make the next first grant look like a grant after a lost record.
            guard: () => fs.Directory.Exists(Folder) ? null : SnapshotStoreResult.Written);

    /// <summary>Steps (3) and (4) of a Clear. Never paused by the Clear marker: a Clear and a withdrawal delete in every state.</summary>
    private SnapshotStoreResult ClearLocked(DateTimeOffset clearedAt)
    {
        // Neither the watermark nor the deletes depend on the access rule: the watermark holds a time only, and an erase must
        // not be refused because the rule cannot be re-applied. The Clear says so in its result.
        var restricted = EnsureFolder();

        // The later time always wins, so a repeated Clear never moves the watermark back. It is durable before the first delete.
        var existing = ReadFile<ClearedFile>(ClearedPath, out var stored);
        var at = existing == FileState.Ok && stored!.ClearedAt > clearedAt ? stored.ClearedAt : clearedAt;
        WriteAtomic(ClearedPath, SnapshotJson.Serialize(new ClearedFile { ClearedAt = at, SchemaVersion = CurrentSchemaVersion }));

        // The month rows, the index, the name files and the journal all go; only the salt and the watermark stay, and every file that
        // is not the app's own (issue #695). A Clear stops at the first delete that fails: the marker pauses the store and the repeat
        // finishes it.
        foreach (var file in SnapshotFiles.OwnFilesIn(fs, Folder, OwnSnapshotFiles.Place.Root, checkContent: true))
        {
            var name = fs.Path.GetFileName(file);
            if (!string.Equals(name, SaltFileName, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(name, ClearedFileName, StringComparison.OrdinalIgnoreCase))
            {
                fs.File.Delete(file);
            }
        }

        foreach (var file in SnapshotFiles.OwnFilesIn(fs, NamesFolder, OwnSnapshotFiles.Place.Names, checkContent: true))
        {
            fs.File.Delete(file);
        }

        DeleteWhenEmpty(NamesFolder);
        LogKept(CountKept(SaltPath, ClearedPath));

        return restricted ? SnapshotStoreResult.Written : SnapshotStoreResult.ClearedWithoutAccessRule;
    }

    /// <summary>
    /// The delete step of a withdrawal in one folder of the store (issue #695): the files of ours go, one by one, and it goes on after
    /// one that cannot be deleted, so that as little of ours as possible stays. The first failure is kept for the caller to throw.
    /// </summary>
    private void DeleteOwnFiles(string folder, OwnSnapshotFiles.Place place, ref Exception? failure)
    {
        try
        {
            foreach (var file in SnapshotFiles.OwnFilesIn(fs, folder, place, checkContent: true))
            {
                TryDelete(file, ref failure);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The folder cannot be listed, for instance a link whose target is gone: our data can still be there.
            failure ??= ex;
        }
    }

    private void TryDelete(string file, ref Exception? failure)
    {
        try
        {
            fs.File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            failure ??= ex;
        }
    }

    private static void ThrowIfFailed(Exception? failure)
    {
        if (failure is not null)
        {
            ExceptionDispatchInfo.Throw(failure);
        }
    }

    /// <summary>
    /// A folder goes only when a listing just before it shows no entry at all, never recursively: a non-recursive delete of a link also
    /// succeeds with files behind it.
    /// </summary>
    private void DeleteWhenEmpty(string folder)
    {
        if (fs.Directory.Exists(folder) && fs.Directory.GetFileSystemEntries(folder).Length == 0)
        {
            fs.Directory.Delete(folder);
        }
    }

    /// <summary>What stays in <c>snapshots/</c> and <c>names/</c> after the deletes, without the files that are kept on purpose.</summary>
    private int CountKept(params string[] ownOnPurpose) =>
        EntriesOf(Folder).Count(entry => !ownOnPurpose.Append(NamesFolder).Contains(entry, StringComparer.OrdinalIgnoreCase))
        + EntriesOf(NamesFolder).Length;

    /// <summary>One line with a count, never a name, when something stays in the store's folders that the deletes did not take.</summary>
    private void LogKept(int kept)
    {
        if (kept > 0)
        {
            logger.LogInformation("Kept {Count} files or folders in the history folder that were not written by this app", kept);
        }
    }

    private string[] EntriesOf(string folder) => fs.Directory.Exists(folder) ? fs.Directory.GetFileSystemEntries(folder) : [];

    public async Task<SnapshotStoreResult> RemoveSessionsAsync(IReadOnlyList<SessionKeyRef> sessions, CancellationToken cancellationToken)
    {
        if (sessions.Count == 0)
        {
            return SnapshotStoreResult.Written;
        }

        return await LockedAsync(
            () => RemoveSessionsLocked(sessions),
            cancellationToken,
            guard: () => !consent.IsGiven(ConsentKinds.UsageHistory)
                ? SnapshotStoreResult.NoConsent
                : fs.Directory.Exists(Folder) ? null : SnapshotStoreResult.SaltMissing).ConfigureAwait(false);
    }

    /// <summary>
    /// Removes every row, session total, slice index entry and file list of the given sessions in one journalled write, whether or
    /// not a session is held (a hold protects a stored session from a read, never from its exclusion). The name rows of the removed
    /// slices go whatever the state of <c>agent-names</c>: the journal names the slices (ids only) in its purge part.
    /// </summary>
    private SnapshotStoreResult RemoveSessionsLocked(IReadOnlyList<SessionKeyRef> sessions)
    {
        if (fs.File.Exists(ClearMarkerPath))
        {
            return SnapshotStoreResult.ClearPending;
        }

        if (CheckWritable(out _, out _) is { } notWritable)
        {
            return notWritable;
        }

        if (Prepare(out var index, consent.IsGiven(ConsentKinds.AgentNames)) is { } paused)
        {
            return paused;
        }

        var keys = sessions.Select(s => ids.SessionKey(s.Source, s.SessionId)).ToHashSet(StringComparer.Ordinal);
        var entries = index.Entries.Where(e => e.Value.Session is { } session && keys.Contains(session)).ToList();
        var removedSessions = keys.Where(index.Sessions.ContainsKey).Order(StringComparer.Ordinal).ToList();
        if (entries.Count == 0 && removedSessions.Count == 0)
        {
            return SnapshotStoreResult.Written;
        }

        // The journal is the one atomic step: a crash before it removes nothing, a crash after it is finished by recovery.
        needsRecovery = true;
        var journal = new JournalFile
        {
            SchemaVersion = CurrentSchemaVersion,
            Rows = [],
            Deleted = [.. entries.Select(e => new JournalDelete(e.Key, e.Value.Month))],
            Sessions = [],
            RemovedSessions = removedSessions,
            PurgedSlices = [.. entries.Where(e => e.Value.Group is not null).Select(e => new JournalPurged(e.Value.Month, e.Key))],
        };
        WriteAtomic(JournalPath, SnapshotJson.Serialize(journal));
        RollForward(journal, index, consent.IsGiven(ConsentKinds.AgentNames));
        needsRecovery = false;
        return SnapshotStoreResult.Written;
    }

    public async Task DeleteNamesAsync(CancellationToken cancellationToken) =>
        await LockedAsync(
            () => DeleteNamesLocked(deleteUnreadableJournal: true),
            cancellationToken,
            // By name only: the guard runs before the file lock, so it opens nothing.
            guard: () => SnapshotFiles.HoldsNamesData(fs, root, checkContent: false) || fs.File.Exists(JournalPath) || fs.File.Exists(JournalTempPath)
                ? null
                : true).ConfigureAwait(false);

    /// <summary>True when the names folder holds a file of ours or nothing, or a journal that can be read holds name parts: what a finished names withdrawal would still have to delete.</summary>
    private bool HasNameDataLocked() =>
        SnapshotFiles.HoldsNamesData(fs, root, checkContent: true)
        || (ReadFile<JournalFile>(JournalPath, out var journal) == FileState.Ok && journal!.Names is not null);

    private bool UnreadableJournalWrittenBeforeLocked(DateTimeOffset instant) =>
        fs.File.Exists(JournalPath)
        && ReadFile<JournalFile>(JournalPath, out _) == FileState.Unreadable
        && TruncateToMilliseconds(fs.File.GetLastWriteTimeUtc(JournalPath)) <= instant;

    // The consent record keeps its times to the millisecond, so the journal time is compared at the same resolution: a journal written in
    // the same millisecond as the answer counts as older (the owner decision on F605-14: equal is older, no extra margin).
    private static DateTimeOffset TruncateToMilliseconds(DateTime utc) =>
        new(utc.Ticks - (utc.Ticks % TimeSpan.TicksPerMillisecond), TimeSpan.Zero);

    private bool DeleteNamesLocked(bool deleteUnreadableJournal)
    {
        // A link on snapshots/ whose target is gone hides names/ and the journal, so both would look absent. Listing the store folder
        // itself first throws then, and the withdrawal is not reported as done.
        _ = EntriesOf(Folder);

        Exception? failure = null;
        DeleteOwnFiles(NamesFolder, OwnSnapshotFiles.Place.Names, ref failure);

        // The name parts of a present journal go too, so a roll-forward can never bring a name row back. ReadFile has already
        // tried a failed read a second time, so a transient failure is read and stripped like any other journal. A journal that
        // is still unreadable may hold name parts that cannot be separated from the rest, so it is deleted whole (the owner's
        // decision of 2026-12-20, privacy): the loss is the metric after-images of a write in flight, which a later pass
        // derives again from the session files while they exist. A failed delete throws, so the withdrawal never reports done
        // while a name part is left.
        // A temp file of the journal holds the same name parts until its move (a write killed before it leaves it behind), and
        // recovery, which removes temp files, does not run while the store is paused. The other temp files hold no names: those
        // under names/ went above, and month and index files carry none. A failed delete throws here too. A journal or temp file
        // that is provably somebody else's stays.
        if (HoldsOwnFile(JournalTempPath))
        {
            TryDelete(JournalTempPath, ref failure);
        }

        switch (ReadFile<JournalFile>(JournalPath, out var journal))
        {
            case FileState.Ok when journal!.Names is not null:
                WriteAtomic(JournalPath, SnapshotJson.Serialize(journal with { Names = null }));
                break;
            case FileState.Unreadable when deleteUnreadableJournal:
                fs.File.Delete(JournalPath);
                break;
            default:
                break;
        }

        ThrowIfFailed(failure);
        DeleteWhenEmpty(NamesFolder);
        LogKept(EntriesOf(NamesFolder).Length);
        return true;
    }

    public async Task DeleteHistoryAsync(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!fs.Directory.Exists(Folder) && !fs.File.Exists(LockPath) && !fs.File.Exists(ClearMarkerPath) && !fs.File.Exists(ClearMarkerTempPath))
            {
                return;
            }

            using var fileLock = await AcquireFileLockAsync(cancellationToken).ConfigureAwait(false);
            DeleteHistoryLocked();
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task RunExclusiveAsync(Action<IExclusiveSteps> body, CancellationToken cancellationToken)
    {
        // A call that creates the lock file and writes nothing else into the data root (the body says so through MarkWritten when it
        // writes the consent record; an entry comparison is a second check for anything else added to the root) (a refused answer, a start-up with nothing to
        // do) must not leave it behind, whatever else the root holds (the token, the logs). The lock file is removed while it is still
        // held, as a withdrawal does, so no other process holds a lock that this removal made stale. A data root that this call
        // created and that is empty afterwards goes too, with a non-recursive delete that fails when anything was put in it meanwhile.
        // A cleanup that fails never replaces the result of the body: the answer is already durable and an empty lock file is
        // harmless, so the failure is logged by type only (never a path) and the lock is left.
        var rootExisted = fs.Directory.Exists(root);
        var lockExisted = fs.File.Exists(LockPath);
        var before = rootExisted ? EntryNames() : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using (var fileLock = await AcquireFileLockAsync(cancellationToken).ConfigureAwait(false))
            {
                var steps = new ExclusiveSteps(this);
                body(steps);
                if (!lockExisted && !steps.Written)
                {
                    TryCleanup(() =>
                    {
                        var after = EntryNames();
                        after.Remove(LockFileName);
                        if (after.SetEquals(before))
                        {
                            fs.File.Delete(LockPath);
                        }
                    });
                }
            }

            if (!rootExisted)
            {
                TryCleanup(() =>
                {
                    if (fs.Directory.Exists(root) && fs.Directory.GetFileSystemEntries(root).Length == 0)
                    {
                        fs.Directory.Delete(root);
                    }
                });
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<T> ReadForExportAsync<T>(Func<SnapshotExportRead, T> alongside, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Without a snapshots folder nothing is stored under it: no lock file is opened and nothing is created.
            if (!fs.Directory.Exists(Folder))
            {
                return alongside(new SnapshotExportRead(new SnapshotRead([], [], SnapshotHealth.Ok), [], OtherFiles()));
            }

            // A read leaves nothing behind: a lock file that this call creates is deleted again while this call still holds it, also when
            // the read throws. A failed delete is logged by type only and never replaces the exception or the result.
            var lockExisted = fs.File.Exists(LockPath);
            using var fileLock = await AcquireFileLockAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return alongside(new SnapshotExportRead(Read(), UnreadableFiles(), OtherFiles()));
            }
            finally
            {
                if (!lockExisted)
                {
                    TryCleanup(() => fs.File.Delete(LockPath));
                }
            }
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>The index and the journal, each when it exists and the store cannot read it, with the text it holds. Both can be listed at once.</summary>
    private List<StoreFileText> UnreadableFiles()
    {
        List<StoreFileText> files = [];
        if (fs.File.Exists(IndexPath) && !TryReadIndex(out _))
        {
            files.Add(new StoreFileText(IndexFileName, TextOf(IndexPath)));
        }

        if (ReadFile<JournalFile>(JournalPath, out _) == FileState.Unreadable)
        {
            files.Add(new StoreFileText(JournalFileName, TextOf(JournalPath)));
        }

        return files;
    }

    /// <summary>
    /// Other stored files that no other field holds whole: the Clear time, the Clear marker, <c>replace-pending.json</c> of the first store
    /// version, every crash temp file of a listed name (<see cref="OwnSnapshotFiles"/>; never the salt's), and the files of
    /// <see cref="FilesNoFieldHolds"/>.
    /// A name is the leaf name, relative to <c>snapshots/</c> where the file sits under it.
    /// </summary>
    private List<StoreFileText> OtherFiles()
    {
        List<string> paths = [];
        AddIfExists(paths, ClearMarkerPath);
        AddIfExists(paths, ClearMarkerTempPath);
        if (fs.Directory.Exists(Folder))
        {
            AddIfExists(paths, ClearedPath);
            AddIfExists(paths, ReplacePendingPath);
            paths.AddRange(FilesNoFieldHolds());
            paths.AddRange(OwnTempFiles(Folder, OwnSnapshotFiles.Place.Root));
            paths.AddRange(OwnTempFiles(NamesFolder, OwnSnapshotFiles.Place.Names));
        }

        return [.. paths
            .Where(path => !string.Equals(fs.Path.GetFileName(path), SaltFileName + ".tmp", StringComparison.OrdinalIgnoreCase))
            .Select(path => new StoreFileText(NameOf(path), TextOf(path)))
            .OrderBy(file => file.Name, StringComparer.Ordinal)];
    }

    /// <summary>
    /// The stored files that the rows and the name rows do not carry whole: a readable index, a readable journal, and every month or name
    /// file that a readable journal lies over or that does not round-trip (a line that does not parse, a line that differs from the
    /// row kept for its key, a key that occurs twice). An unreadable index or journal is in the unreadable files, not here.
    /// </summary>
    private List<string> FilesNoFieldHolds()
    {
        List<string> paths = [];
        if (fs.File.Exists(IndexPath) && TryReadIndex(out _))
        {
            paths.Add(IndexPath);
        }

        HashSet<string> monthsLaidOver = [];
        HashSet<string> namesLaidOver = [];
        if (ReadFile<JournalFile>(JournalPath, out var journal) == FileState.Ok)
        {
            paths.Add(JournalPath);
            monthsLaidOver.UnionWith(journal!.Rows.Select(r => r.Month));
            monthsLaidOver.UnionWith(journal.Deleted.Select(d => d.Month));
            namesLaidOver.UnionWith((journal.PurgedSlices ?? []).Select(p => p.Month));
            namesLaidOver.UnionWith((journal.Names ?? []).Select(n => n.Month));
        }

        paths.AddRange(MonthFiles().Where(file =>
            monthsLaidOver.Contains(fs.Path.GetFileNameWithoutExtension(file)) || !ExportedWhole(file, RoundTripOfRow)));
        paths.AddRange(NameMonthFiles().Where(file =>
            namesLaidOver.Contains(fs.Path.GetFileNameWithoutExtension(file)) || !ExportedWhole(file, RoundTripOfName)));

        return paths;
    }

    private static (string Key, string Canonical)? RoundTripOfRow(string line) =>
        SnapshotJson.TryParse(line, out ContributionRecord? row) ? (row!.ContributionId, SnapshotJson.Serialize(row)) : null;

    private static (string Key, string Canonical)? RoundTripOfName(string line) =>
        SnapshotJson.TryParse(line, out NameRecord? row) ? (NameKey(row!), SnapshotJson.Serialize(row!)) : null;

    private bool ExportedWhole(string path, Func<string, (string Key, string Canonical)?> roundTrip)
    {
        HashSet<string> keys = new(StringComparer.Ordinal);
        foreach (var line in fs.File.ReadAllLines(path))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var parsed = roundTrip(line);
            if (parsed is null || parsed.Value.Canonical != line || !keys.Add(parsed.Value.Key))
            {
                return false;
            }
        }

        return true;
    }

    private void AddIfExists(List<string> paths, string path)
    {
        if (fs.File.Exists(path))
        {
            paths.Add(path);
        }
    }

    private string NameOf(string path) =>
        fs.Path.GetDirectoryName(path) == NamesFolder ? NamesFolderName + "/" + fs.Path.GetFileName(path) : fs.Path.GetFileName(path);

    /// <summary>The file as UTF-8 text with replacement characters and no byte order mark; null when its bytes cannot be read.</summary>
    private string? TextOf(string path)
    {
        try
        {
            var bytes = fs.File.ReadAllBytes(path);
            var start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            return Encoding.UTF8.GetString(bytes, start, bytes.Length - start);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogDebug("A store file could not be read as text ({ExceptionType})", ex.GetType().Name);
            return null;
        }
    }

    private HashSet<string> EntryNames() =>
        fs.Directory.Exists(root)
            ? new HashSet<string>(fs.Directory.GetFileSystemEntries(root).Select(e => fs.Path.GetFileName(e)), StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private void TryCleanup(Action cleanup)
    {
        try
        {
            cleanup();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogDebug("A leftover lock file or data folder could not be removed ({ExceptionType})", ex.GetType().Name);
        }
    }

    private void DeleteHistoryLocked()
    {
        Exception? failure = null;
        DeleteOwnFiles(NamesFolder, OwnSnapshotFiles.Place.Names, ref failure);
        DeleteOwnFiles(Folder, OwnSnapshotFiles.Place.Root, ref failure);

        // Before the marker and the lock are touched, so that the withdrawal is never reported as done with data of ours left.
        ThrowIfFailed(failure);
        DeleteWhenEmpty(NamesFolder);
        DeleteWhenEmpty(Folder);
        LogKept(CountKept());

        // A withdrawal deletes both copies of the Clear watermark that live beside the folder: the marker and the temp file that a
        // killed marker write leaves.
        DeleteClearMarkerLocked();

        // The lock file is deleted while this store still holds it: it is opened with FileShare.Delete for that reason.
        fs.File.Delete(LockPath);
        folderReady = false;
    }

    private void DeleteClearMarkerLocked()
    {
        if (fs.File.Exists(ClearMarkerPath))
        {
            fs.File.Delete(ClearMarkerPath);
        }

        if (fs.File.Exists(ClearMarkerTempPath))
        {
            fs.File.Delete(ClearMarkerTempPath);
        }
    }

    private ClearMarkerRead ReadClearMarkerLocked() =>
        ReadFile<ClearMarkerFile>(ClearMarkerPath, out var marker) switch
        {
            FileState.Ok => new ClearMarkerRead(ClearMarkerState.Ok, marker!.ClearedAt),
            FileState.Unreadable => new ClearMarkerRead(ClearMarkerState.Unreadable, null),
            _ => new ClearMarkerRead(ClearMarkerState.Missing, null),
        };

    private SnapshotStoreResult RecoverLocked()
    {
        // Recovery runs only while usage-history is given; without a folder there is nothing to recover and nothing is created.
        if (!consent.IsGiven(ConsentKinds.UsageHistory))
        {
            return SnapshotStoreResult.NoConsent;
        }

        if (!fs.Directory.Exists(Folder))
        {
            return SnapshotStoreResult.Written;
        }

        // A Clear that began and did not finish pauses the store: a journal must not be rolled forward over rows the Clear deletes.
        if (fs.File.Exists(ClearMarkerPath))
        {
            return SnapshotStoreResult.ClearPending;
        }

        var refused = CheckWritable(out _, out _) ?? Prepare(out _, consent.IsGiven(ConsentKinds.AgentNames));
        return refused ?? SnapshotStoreResult.Written;
    }

    private sealed class ExclusiveSteps(SnapshotStore store) : IExclusiveSteps
    {
        public SnapshotStoreResult Recover() => store.RecoverLocked();

        public void DeleteHistory() => store.DeleteHistoryLocked();

        public GrantSaltResult CreateSaltForGrant(GrantFacts facts) => store.CreateSaltLocked(facts);

        public NewProjectKeyResult StartNewProjectKey(DateTimeOffset? consentClearedAt) => store.StartNewProjectKeyLocked(consentClearedAt);

        public bool HasNameData() => store.HasNameDataLocked();

        public bool HasUnreadableJournalWrittenBefore(DateTimeOffset instant) => store.UnreadableJournalWrittenBeforeLocked(instant);

        public bool Written { get; private set; }

        public void MarkWritten() => Written = true;

        public void DeleteNames(bool deleteUnreadableJournal) => store.DeleteNamesLocked(deleteUnreadableJournal);

        public ClearMarkerRead ReadClearMarker() => store.ReadClearMarkerLocked();

        public void WriteClearMarker(DateTimeOffset at) =>
            store.WriteAtomic(store.ClearMarkerPath, SnapshotJson.Serialize(new ClearMarkerFile { ClearedAt = at, SchemaVersion = CurrentSchemaVersion }));

        public SnapshotStoreResult ClearData(DateTimeOffset at) => store.ClearLocked(at);

        public void DeleteClearMarker() => store.DeleteClearMarkerLocked();

        public bool HasSnapshotsFolder() => SnapshotFiles.HoldsSnapshotsData(store.fs, store.root, checkContent: true);
    }

    private static SnapshotUpsertResult Refused(SnapshotStoreResult result) => new(result, []);

    private static string MonthOf(DateOnly day) => day.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    private static string NameKey(NameRecord name) => string.Join('\u001f', name.ContributionId, name.Kind, name.Name);

    private static string SessionOf(string source, string sessionId) => source + '\u001f' + sessionId;

    private string? GroupOf(ContributionRecord row) =>
        row.IsSessionTotal || row.FileKey is null ? null : ids.FileGroupKey(row.Source, row.SessionId, row.FileKey);

    private static T? Max<T>(T? a, T? b)
        where T : struct, IComparable<T> =>
        a is null ? b : b is null ? a : a.Value.CompareTo(b.Value) >= 0 ? a : b;

    /// <summary>A stored value against a value that the read cannot give counts as lower; a stored null against a value does not, and null against null is equal.</summary>
    private static bool Lower<T>(T? stored, T? incoming)
        where T : struct, IComparable<T> =>
        stored is not null && (incoming is null || incoming.Value.CompareTo(stored.Value) < 0);

    /// <summary>Whether the incoming slice would lower any measure field of the stored one.</summary>
    private static bool Lowers(ContributionRecord stored, ContributionRecord incoming) =>
        Lower(stored.InputTokens, incoming.InputTokens)
        || Lower(stored.OutputTokens, incoming.OutputTokens)
        || Lower(stored.CacheReadTokens, incoming.CacheReadTokens)
        || Lower(stored.CacheWriteTokens, incoming.CacheWriteTokens)
        || Lower(stored.ReasoningTokens, incoming.ReasoningTokens)
        || Lower(stored.CostUsd, incoming.CostUsd)
        || Lower(stored.CostPremiumRequests, incoming.CostPremiumRequests)
        || Lower(stored.CostNanoAiu, incoming.CostNanoAiu)
        || Lower(stored.ToolCalls, incoming.ToolCalls)
        || Lower(stored.ToolFailures, incoming.ToolFailures)
        || Lower(stored.SkillInvocations, incoming.SkillInvocations)
        || Lower(stored.SubagentInvocations, incoming.SubagentInvocations)
        || Lower(stored.Hooks, incoming.Hooks)
        || Lower(stored.HookFailures, incoming.HookFailures)
        || Lower(stored.PermissionDenials, incoming.PermissionDenials)
        || Lower(stored.UserTurns, incoming.UserTurns)
        || Lower(stored.AssistantTurns, incoming.AssistantTurns)
        || Lower(stored.SubagentAssistantTurns, incoming.SubagentAssistantTurns)
        || Lower(stored.Requests, incoming.Requests);

    /// <summary>A stored name count that the batch drops or lowers.</summary>
    private static bool NamesLower(IEnumerable<NameRecord> stored, IReadOnlyDictionary<string, NameRecord> incoming) =>
        stored.Any(s => !incoming.TryGetValue(NameKey(s), out var next) || next.Count < s.Count);

    /// <summary>
    /// A complete read replaces the stored row, lower values included; its day stays the stored one (fixed at first write). An
    /// incomplete read never lowers a value (a session that would lower one is held before it gets here) and never downgrades the
    /// harness evidence.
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

    private SnapshotUpsertResult Upsert(
        IReadOnlyList<ContributionRecord> contributions,
        IReadOnlyList<NameRecord> names,
        IReadOnlyList<SessionRead> sessionsRead,
        DateTimeOffset builtAt,
        bool writeNames)
    {
        // A Clear that began and did not finish pauses the store: a batch must not be written next to rows the Clear deletes.
        if (fs.File.Exists(ClearMarkerPath))
        {
            return Refused(SnapshotStoreResult.ClearPending);
        }

        if (CheckWritable(out var hasher, out var cleared) is { } notWritable)
        {
            return Refused(notWritable);
        }

        // At or before the Clear instant: an equal instant cannot tell a batch parsed before the Clear from one parsed after it.
        if (cleared is not null && builtAt <= cleared.ClearedAt)
        {
            return Refused(SnapshotStoreResult.BatchBuiltBeforeClear);
        }

        if (contributions.Any(c => !string.Equals(c.SaltId, hasher!.SaltId, StringComparison.Ordinal)))
        {
            return Refused(SnapshotStoreResult.SaltMismatch);
        }

        // A slice without a file key could never have its stale copies replaced, which double counts: the batch is refused.
        if (contributions.Any(c => !c.IsSessionTotal && c.FileKey is null))
        {
            return Refused(SnapshotStoreResult.SliceWithoutFileKey);
        }

        var sessions = MergeSessions(sessionsRead);
        if (contributions.Any(c => !sessions.TryGetValue(SessionOf(c.Source, c.SessionId), out var s) || (!c.IsSessionTotal && s.Files.All(f => f.FileKey != c.FileKey))))
        {
            return Refused(SnapshotStoreResult.SessionNotListed);
        }

        // Recovery runs before the first write; any pause it meets ends the call here, with nothing written or deleted.
        if (Prepare(out var index, writeNames) is { } paused)
        {
            return Refused(paused);
        }

        var work = new Work();
        var plan = new Plan();
        var held = new List<HeldSession>();
        var rowsBySession = contributions.GroupBy(c => SessionOf(c.Source, c.SessionId), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.GroupBy(c => c.ContributionId, StringComparer.Ordinal).Select(r => r.Last()).ToList(), StringComparer.Ordinal);
        var namesBySlice = names.ToLookup(n => n.ContributionId, StringComparer.Ordinal);
        var storedBySession = index.Entries.ToLookup(e => e.Value.Session ?? string.Empty, StringComparer.Ordinal);

        foreach (var (key, session) in sessions)
        {
            var rows = rowsBySession.GetValueOrDefault(key) ?? [];
            var sessionKey = ids.SessionKey(session.Source, session.SessionId);
            var stored = storedBySession[sessionKey].ToList();
            var listed = ListedGroups(session);
            if (Decide(session, sessionKey, listed, rows, namesBySlice, stored, index, work, writeNames, out var stale) is { } reason)
            {
                held.Add(new HeldSession(session.Source, session.SessionId, reason));
                continue;
            }

            Stage(sessionKey, listed, rows, namesBySlice, stale, index, work, plan, writeNames);
        }

        if (plan.IsEmpty)
        {
            return new SnapshotUpsertResult(SnapshotStoreResult.Written, held);
        }

        // 1. the index with the old and the new entries; 2. the journal; 3 to 5. the month and name files, the index without the
        // deleted entries and with the file lists of the sessions written, and the journal is deleted: the roll-forward.
        needsRecovery = true;
        if (plan.IndexChanged)
        {
            WriteIndex(index);
        }

        var journal = BuildJournal(plan, work, writeNames);
        WriteAtomic(JournalPath, SnapshotJson.Serialize(journal));
        RollForward(journal, index, writeNames);
        needsRecovery = false;
        return new SnapshotUpsertResult(SnapshotStoreResult.Written, held);
    }

    private static Dictionary<string, SessionRead> MergeSessions(IReadOnlyList<SessionRead> sessionsRead) =>
        sessionsRead.GroupBy(s => SessionOf(s.Source, s.SessionId), StringComparer.Ordinal).ToDictionary(
            g => g.Key,
            g => new SessionRead(
                g.First().Source,
                g.First().SessionId,
                g.Any(s => s.ContinuationOnly),
                [.. g.SelectMany(s => s.Files).GroupBy(f => f.FileKey, StringComparer.Ordinal).Select(f => new FileRead(f.Key, f.Any(x => x.ReadKind == ReadKind.Incomplete) ? ReadKind.Incomplete : ReadKind.Complete))]),
            StringComparer.Ordinal);

    /// <summary>The file group key of every file the read listed, with how completely it was read.</summary>
    private Dictionary<string, ReadKind> ListedGroups(SessionRead session) =>
        session.Files.ToDictionary(f => ids.FileGroupKey(session.Source, session.SessionId, f.FileKey), f => f.ReadKind, StringComparer.Ordinal);

    /// <summary>
    /// The first hold reason that applies to a session, in the order of <see cref="HoldReason"/>, or null. Nothing is changed. The
    /// stale slices of a session that is written come out in <paramref name="stale"/>: stored slices of a file that was read
    /// completely and that the read did not produce.
    /// </summary>
    private HoldReason? Decide(
        SessionRead session,
        string sessionKey,
        Dictionary<string, ReadKind> listed,
        List<ContributionRecord> rows,
        ILookup<string, NameRecord> namesBySlice,
        List<KeyValuePair<string, IndexEntry>> stored,
        IndexFile index,
        Work work,
        bool writeNames,
        out List<string> stale)
    {
        stale = [];
        var storedSlices = stored.Where(e => e.Value.Group is not null).ToList();

        // 1. A file that the index keeps for the session and the read did not list: held for good.
        var kept = storedSlices.Select(e => e.Value.Group!).Concat(index.Sessions.GetValueOrDefault(sessionKey) ?? []);
        if (kept.Any(g => !listed.ContainsKey(g)))
        {
            return HoldReason.FileMissing;
        }

        var batch = rows.Where(r => !r.IsSessionTotal).ToDictionary(r => r.ContributionId, StringComparer.Ordinal);

        // 2. An incomplete read that would drop or lower something it stored.
        if (storedSlices.Any(e => listed[e.Value.Group!] == ReadKind.Incomplete && WouldLower(e, batch, namesBySlice, work, writeNames)))
        {
            return HoldReason.IncompleteWouldLower;
        }

        // 3. A session id in more than one project folder is written only as a continuation.
        if (session.ContinuationOnly && storedSlices.Any(e => WouldLower(e, batch, namesBySlice, work, writeNames)))
        {
            return HoldReason.NotContinuation;
        }

        // 4. A slice with name rows that would be removed as stale while the names cannot be rewritten.
        stale = [.. storedSlices.Where(e => listed[e.Value.Group!] == ReadKind.Complete && !batch.ContainsKey(e.Key)).Select(e => e.Key)];
        if (!writeNames && stale.Any(id => NameRows(work, index.Entries[id].Month).Values.Any(n => n.ContributionId == id)))
        {
            return HoldReason.NamesKept;
        }

        return null;
    }

    /// <summary>The batch drops the stored slice, lowers one of its measure fields, or (while names are given) drops or lowers a stored name count.</summary>
    private bool WouldLower(
        KeyValuePair<string, IndexEntry> entry,
        Dictionary<string, ContributionRecord> batch,
        ILookup<string, NameRecord> namesBySlice,
        Work work,
        bool writeNames)
    {
        if (!batch.TryGetValue(entry.Key, out var incoming))
        {
            return true;
        }

        if (Rows(work, entry.Value.Month).TryGetValue(entry.Key, out var storedRow) && Lowers(storedRow, incoming))
        {
            return true;
        }

        var incomingNames = namesBySlice[entry.Key].GroupBy(NameKey, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
        return writeNames && NamesLower(NameRows(work, entry.Value.Month).Values.Where(n => n.ContributionId == entry.Key), incomingNames);
    }

    /// <summary>Applies a session that is not held to the work in memory and records what the journal must hold.</summary>
    private void Stage(
        string sessionKey,
        Dictionary<string, ReadKind> listed,
        List<ContributionRecord> batchRows,
        ILookup<string, NameRecord> namesBySlice,
        List<string> stale,
        IndexFile index,
        Work work,
        Plan plan,
        bool writeNames)
    {
        // The read kind of a slice is the one of its file (FileRead.ReadKind), the same that decided the hold and the stale set; a row's
        // own kind cannot disagree with it. A session total has no file, so it keeps its own.
        var rows = batchRows
            .Select(r => GroupOf(r) is { } group && listed.TryGetValue(group, out var kind) ? r with { ReadKind = kind } : r)
            .ToList();
        foreach (var row in rows)
        {
            index.Entries.TryGetValue(row.ContributionId, out var entry);
            var month = entry?.Month ?? MonthOf(row.Day);
            var group = GroupOf(row) ?? entry?.Group;
            var monthRows = Rows(work, month);
            var incoming = row with { FileKey = null };
            var next = monthRows.TryGetValue(row.ContributionId, out var existing) ? Reconcile(existing, incoming) : incoming;
            if (existing is null || next != existing)
            {
                monthRows[row.ContributionId] = next;
                plan.Rows.Add(new JournalRow(month, group, sessionKey, next));
            }

            if (entry is null || entry.Group != group || entry.Session != sessionKey)
            {
                index.Entries[row.ContributionId] = new IndexEntry(month, group, sessionKey);
                plan.IndexChanged = true;
            }
        }

        if (writeNames)
        {
            StageNames(rows.Where(r => !r.IsSessionTotal), namesBySlice, index, work, plan);
        }

        foreach (var id in stale)
        {
            var month = index.Entries[id].Month;
            Rows(work, month).Remove(id);
            plan.Deleted.Add(new JournalDelete(id, month));
            if (writeNames)
            {
                // The name rows of a deleted slice go with it: its journal part is the empty set.
                var all = NameRows(work, month);
                foreach (var key in all.Where(kv => kv.Value.ContributionId == id).Select(kv => kv.Key).ToList())
                {
                    all.Remove(key);
                }

                plan.NameSlices.Add((month, id));
            }
        }

        var list = listed.Keys.Order(StringComparer.Ordinal).ToList();
        if (!index.Sessions.TryGetValue(sessionKey, out var current) || !current.SequenceEqual(list, StringComparer.Ordinal))
        {
            plan.Sessions[sessionKey] = list;
        }
    }

    /// <summary>A complete read replaces the name rows of its slice; an incomplete read keeps the larger count of each name.</summary>
    private void StageNames(IEnumerable<ContributionRecord> slices, ILookup<string, NameRecord> namesBySlice, IndexFile index, Work work, Plan plan)
    {
        foreach (var slice in slices)
        {
            var month = index.Entries[slice.ContributionId].Month;
            var all = NameRows(work, month);
            var existing = all.Where(kv => kv.Value.ContributionId == slice.ContributionId).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
            var incoming = namesBySlice[slice.ContributionId].GroupBy(NameKey, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
            var after = new Dictionary<string, NameRecord>(incoming, StringComparer.Ordinal);
            if (slice.ReadKind != ReadKind.Complete)
            {
                foreach (var (key, name) in existing)
                {
                    after[key] = after.TryGetValue(key, out var added) ? added with { Count = Math.Max(added.Count, name.Count) } : name;
                }
            }

            if (existing.Count == after.Count && existing.All(kv => after.TryGetValue(kv.Key, out var next) && next == kv.Value))
            {
                continue;
            }

            foreach (var key in existing.Keys)
            {
                all.Remove(key);
            }

            foreach (var (key, name) in after)
            {
                all[key] = name;
            }

            plan.NameSlices.Add((month, slice.ContributionId));
        }
    }

    private JournalFile BuildJournal(Plan plan, Work work, bool writeNames) => new()
    {
        SchemaVersion = CurrentSchemaVersion,
        Rows = plan.Rows,
        Deleted = plan.Deleted,
        Sessions = plan.Sessions,

        // While agent-names is not given the journal has no name part, and a journal without one never deletes a name row.
        Names = writeNames
            ? [.. plan.NameSlices.Select(t => new JournalNames(t.Month, t.Slice, [.. NameRows(work, t.Month).Values.Where(n => n.ContributionId == t.Slice)]))]
            : null,
    };

    /// <summary>
    /// Steps 3 to 5 of a write, and the whole of recovery's first step: applies the after-images of the journal to the month and name
    /// files, writes the index without the deleted entries and with the session file lists, and deletes the journal. Applying the
    /// same journal twice gives the same files, so a crash anywhere in here is repaired by running it again.
    /// </summary>
    private void RollForward(JournalFile journal, IndexFile index, bool applyNames)
    {
        var work = new Work();
        foreach (var written in journal.Rows)
        {
            Rows(work, written.Month)[written.Row.ContributionId] = written.Row;
            work.DirtyMonths.Add(written.Month);
            index.Entries[written.Row.ContributionId] = new IndexEntry(written.Month, written.Group, written.Session);
        }

        foreach (var deleted in journal.Deleted)
        {
            if (Rows(work, deleted.Month).Remove(deleted.Id))
            {
                work.DirtyMonths.Add(deleted.Month);
            }
        }

        if (applyNames && journal.Names is not null)
        {
            foreach (var set in journal.Names)
            {
                var all = NameRows(work, set.Month);
                foreach (var key in all.Where(kv => kv.Value.ContributionId == set.SliceId).Select(kv => kv.Key).ToList())
                {
                    all.Remove(key);
                }

                foreach (var name in set.Names)
                {
                    all[NameKey(name)] = name;
                }

                work.DirtyNameMonths.Add(set.Month);
            }
        }

        // The purge part names slices by id: their name rows go whatever the state of agent-names, and a names withdrawal leaves
        // it alone because it holds no name text.
        foreach (var purged in journal.PurgedSlices ?? [])
        {
            var all = NameRows(work, purged.Month);
            var gone = all.Where(kv => kv.Value.ContributionId == purged.SliceId).Select(kv => kv.Key).ToList();
            foreach (var key in gone)
            {
                all.Remove(key);
            }

            if (gone.Count > 0)
            {
                work.DirtyNameMonths.Add(purged.Month);
            }
        }

        FlushWork(work);
        foreach (var deleted in journal.Deleted)
        {
            index.Entries.Remove(deleted.Id);
        }

        foreach (var (sessionKey, groups) in journal.Sessions)
        {
            index.Sessions[sessionKey] = groups;
        }

        foreach (var sessionKey in journal.RemovedSessions ?? [])
        {
            index.Sessions.Remove(sessionKey);
        }

        WriteIndex(index);
        fs.File.Delete(JournalPath);
    }

    private void FlushWork(Work work)
    {
        foreach (var month in work.DirtyMonths)
        {
            WriteLines(MonthPath(month), work.Months[month].Values.Select(r => SnapshotJson.Serialize(r)));
        }

        foreach (var month in work.DirtyNameMonths)
        {
            // A file called names is never ours and would make every write of names fail.
            if (fs.File.Exists(NamesFolder))
            {
                Rename(NamesFolder);
            }

            fs.Directory.CreateDirectory(NamesFolder);
            WriteLines(NamesPath(month), work.NameMonths[month].Values.Select(n => SnapshotJson.Serialize(n)));
        }
    }

    /// <summary>The checks every write and recovery share: the folder rule, a usable salt and a readable watermark.</summary>
    private SnapshotStoreResult? CheckWritable(out ProjectHasher? hasher, out ClearedFile? cleared)
    {
        hasher = null;
        cleared = null;
        if (!EnsureFolder())
        {
            return SnapshotStoreResult.FolderNotRestricted;
        }

        var saltState = ReadSalt(out hasher);
        if (saltState != FileState.Ok)
        {
            return saltState == FileState.Missing ? SnapshotStoreResult.SaltMissing : SnapshotStoreResult.SaltUnreadable;
        }

        return ReadFile(ClearedPath, out cleared) == FileState.Unreadable ? SnapshotStoreResult.WatermarkUnreadable : null;
    }

    /// <summary>
    /// Recovery, for a store that is writable: removes leftover temp files, rolls a present journal forward, then removes every index
    /// entry that has no row in the month files. A month index or a journal that cannot be read pauses it, and nothing is deleted.
    /// The entry check runs once per start and after a write that did not finish, and always after a journal.
    /// </summary>
    private SnapshotStoreResult? Prepare(out IndexFile index, bool applyNames)
    {
        DeleteTempFiles(Folder, OwnSnapshotFiles.Place.Root);
        DeleteTempFiles(NamesFolder, OwnSnapshotFiles.Place.Names);
        if (!TryReadIndex(out index))
        {
            return SnapshotStoreResult.IndexUnreadable;
        }

        var journalState = ReadFile<JournalFile>(JournalPath, out var journal);
        if (journalState == FileState.Unreadable)
        {
            return SnapshotStoreResult.JournalUnreadable;
        }

        if (journalState == FileState.Ok)
        {
            RollForward(journal!, index, applyNames);
        }

        if (journalState == FileState.Ok || needsRecovery)
        {
            RemoveEntriesWithoutRow(index);
            needsRecovery = false;
        }

        return null;
    }

    private void RemoveEntriesWithoutRow(IndexFile index)
    {
        var work = new Work();
        var orphans = index.Entries.Where(e => !Rows(work, e.Value.Month).ContainsKey(e.Key)).Select(e => e.Key).ToList();
        if (orphans.Count == 0)
        {
            return;
        }

        foreach (var id in orphans)
        {
            index.Entries.Remove(id);
        }

        WriteIndex(index);
    }

    private SnapshotRead Read()
    {
        var health = SnapshotHealth.Ok;
        if (!TryReadIndex(out _))
        {
            health = SnapshotHealth.IndexUnreadable;
        }

        var journalState = ReadFile<JournalFile>(JournalPath, out var journal);
        if (journalState == FileState.Unreadable && health == SnapshotHealth.Ok)
        {
            health = SnapshotHealth.JournalUnreadable;
        }

        var work = new Work();
        foreach (var file in MonthFiles())
        {
            Rows(work, fs.Path.GetFileNameWithoutExtension(file));
        }

        foreach (var file in NameMonthFiles())
        {
            NameRows(work, fs.Path.GetFileNameWithoutExtension(file));
        }

        // The journal that can be read lies over the files in memory: no state shows a partial write.
        if (journalState == FileState.Ok)
        {
            foreach (var written in journal!.Rows)
            {
                Rows(work, written.Month)[written.Row.ContributionId] = written.Row;
            }

            foreach (var deleted in journal.Deleted)
            {
                Rows(work, deleted.Month).Remove(deleted.Id);
            }

            foreach (var purged in journal.PurgedSlices ?? [])
            {
                var all = NameRows(work, purged.Month);
                foreach (var key in all.Where(kv => kv.Value.ContributionId == purged.SliceId).Select(kv => kv.Key).ToList())
                {
                    all.Remove(key);
                }
            }

            // The name parts lie over the name files only while agent-names is given, as the roll-forward applies them.
            foreach (var set in consent.IsGiven(ConsentKinds.AgentNames) ? journal.Names ?? [] : [])
            {
                var all = NameRows(work, set.Month);
                foreach (var key in all.Where(kv => kv.Value.ContributionId == set.SliceId).Select(kv => kv.Key).ToList())
                {
                    all.Remove(key);
                }

                foreach (var name in set.Names)
                {
                    all[NameKey(name)] = name;
                }
            }
        }

        return new SnapshotRead(
            [.. work.Months.Values.SelectMany(m => m.Values)],
            [.. work.NameMonths.Values.SelectMany(m => m.Values)],
            health);
    }

    private void DeleteTempFiles(string folder, OwnSnapshotFiles.Place place)
    {
        foreach (var file in OwnTempFiles(folder, place).Where(path => SnapshotFiles.IsOwnFile(fs, path, place, checkContent: true)))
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

    /// <summary>The same as <see cref="LockedAsync{T}"/> for a result that is a reference type.</summary>
    private async Task<T> LockedRefAsync<T>(Func<T> action, CancellationToken cancellationToken, Func<T?>? guard = null)
        where T : class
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
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                // The folder is created inside the loop: another process may delete an empty data root it created between our two calls.
                fs.Directory.CreateDirectory(root);
                return fs.FileStream.New(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Delete);
            }
            catch (DirectoryNotFoundException) when (attempt < LockAttempts)
            {
                logger.LogDebug("The data folder was removed while taking the store lock; trying again");
            }
            catch (IOException) when (attempt < LockAttempts)
            {
                logger.LogDebug("The store lock is held elsewhere; trying again");
                await Task.Delay(LockRetryDelay, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private IEnumerable<string> MonthFiles() => SnapshotFiles.OwnMonthFilesIn(fs, Folder, OwnSnapshotFiles.Place.Root);

    private IEnumerable<string> NameMonthFiles() => SnapshotFiles.OwnMonthFilesIn(fs, NamesFolder, OwnSnapshotFiles.Place.Names);

    /// <summary>The folder of the store that <paramref name="path"/> sits in directly; null outside them, as for the Clear marker.</summary>
    private OwnSnapshotFiles.Place? PlaceOf(string path)
    {
        // Full paths, because a data root written with forward slashes must not hide that the file sits in a folder of the store.
        var parent = fs.Path.GetFullPath(fs.Path.GetDirectoryName(path)!);
        return string.Equals(parent, fs.Path.GetFullPath(Folder), StringComparison.OrdinalIgnoreCase) ? OwnSnapshotFiles.Place.Root
            : string.Equals(parent, fs.Path.GetFullPath(NamesFolder), StringComparison.OrdinalIgnoreCase) ? OwnSnapshotFiles.Place.Names
            : null;
    }

    /// <summary>True when a file at <paramref name="path"/> is the app's own. For the store a file of somebody else's is not there.</summary>
    private bool HoldsOwnFile(string path) =>
        fs.File.Exists(path) && PlaceOf(path) is { } place && SnapshotFiles.IsOwnFile(fs, path, place, checkContent: true);

    private IEnumerable<string> OwnTempFiles(string folder, OwnSnapshotFiles.Place place) =>
        fs.Directory.Exists(folder)
            ? fs.Directory.GetFiles(folder).Where(path =>
                path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) && OwnSnapshotFiles.Find(place, fs.Path.GetFileName(path)) is not null)
            : [];

    private string MonthPath(string month) => fs.Path.Combine(Folder, month + ".jsonl");

    private string NamesPath(string month) => fs.Path.Combine(NamesFolder, month + ".jsonl");

    private FileState ReadFile<T>(string path, out T? value)
        where T : class
    {
        value = null;

        // The Clear marker is beside the store's folders and is always ours.
        if (!(PlaceOf(path) is null ? fs.File.Exists(path) : HoldsOwnFile(path)))
        {
            return FileState.Missing;
        }

        // A read that fails with an IOException is tried once more, so a transient failure (a scanner holding the file) is not taken for
        // a file that cannot be read; text that does not parse is not retried.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return SnapshotJson.TryRead(fs.File.ReadAllText(path), out value) ? FileState.Ok : FileState.Unreadable;
            }
            catch (IOException) when (attempt == 1)
            {
                logger.LogDebug("A store file could not be read; trying once more");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return FileState.Unreadable;
            }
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
            case FileState.Ok when file!.Entries is not null && file.Sessions is not null && file.Entries.Values.All(e => !string.IsNullOrEmpty(e.Month)):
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

    private Dictionary<string, ContributionRecord> Rows(Work work, string month)
    {
        if (work.Months.TryGetValue(month, out var rows))
        {
            return rows;
        }

        rows = new Dictionary<string, ContributionRecord>(StringComparer.Ordinal);
        var path = MonthPath(month);
        if (HoldsOwnFile(path))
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
        if (HoldsOwnFile(path))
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
            // A month with no lines left loses its file, but never a file of somebody else's.
            if (HoldsOwnFile(path))
            {
                fs.File.Delete(path);
            }

            return;
        }

        WriteAtomic(path, text);
    }

    /// <summary>
    /// Temp, flush to disk, replace. The temp file sits beside the target, so it is inside <c>snapshots/</c> or <c>snapshots/names/</c>; a
    /// failure leaves the previous file intact. Every write of the store comes through here, so what somebody else has under either name is
    /// renamed first (<see cref="SetAside"/>); when that fails, nothing is replaced.
    /// </summary>
    private void WriteAtomic(string path, string text)
    {
        var temp = path + ".tmp";
        SetAside(temp);
        using (var stream = fs.FileStream.New(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(Utf8.GetBytes(text));
            stream.Flush(flushToDisk: true);
        }

        SetAside(path);
        fs.File.Move(temp, path, overwrite: true);
    }

    /// <summary>
    /// Renames what a write would destroy at <paramref name="path"/> (issue #695): a file that is provably somebody else's, or a folder
    /// on a file name, which is never ours. Only inside <c>snapshots/</c> and <c>names/</c>; the Clear marker is beside them.
    /// </summary>
    private void SetAside(string path)
    {
        if (PlaceOf(path) is null)
        {
            return;
        }

        var theirs = fs.File.Exists(path) ? !HoldsOwnFile(path) : fs.Directory.Exists(path);
        if (theirs)
        {
            Rename(path);
        }
    }

    /// <summary>A rename in the same folder, never over another entry; the content, times and attributes stay.</summary>
    private void Rename(string path)
    {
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

        logger.LogInformation("A file or folder in the history folder that was not written by this app was renamed, so that the app can use its name");
    }

    private sealed class Work
    {
        public Dictionary<string, Dictionary<string, ContributionRecord>> Months { get; } = new(StringComparer.Ordinal);

        public HashSet<string> DirtyMonths { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, Dictionary<string, NameRecord>> NameMonths { get; } = new(StringComparer.Ordinal);

        public HashSet<string> DirtyNameMonths { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>What one upsert changes: the rows it writes, the slices it deletes, the slices whose name rows change, and the sessions whose file list changes.</summary>
    private sealed class Plan
    {
        public List<JournalRow> Rows { get; } = [];

        public List<JournalDelete> Deleted { get; } = [];

        public HashSet<(string Month, string Slice)> NameSlices { get; } = [];

        public Dictionary<string, List<string>> Sessions { get; } = new(StringComparer.Ordinal);

        public bool IndexChanged { get; set; }

        public bool IsEmpty => Rows.Count == 0 && Deleted.Count == 0 && NameSlices.Count == 0 && Sessions.Count == 0 && !IndexChanged;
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

    /// <summary>The Clear time of a Clear that has begun (<c>snapshots.clear-pending</c>): the time only, as in <c>cleared.json</c>.</summary>
    private sealed record ClearMarkerFile
    {
        public required DateTimeOffset ClearedAt { get; init; }

        public int SchemaVersion { get; init; }
    }

    /// <summary>The after-image of one row: its month, its file group key and session key for the index, and the row.</summary>
    private sealed record JournalRow(string Month, string? Group, string Session, ContributionRecord Row);

    private sealed record JournalDelete(string Id, string Month);

    /// <summary>The full set of name rows of one slice after the write; an empty set deletes them.</summary>
    private sealed record JournalNames(string Month, string SliceId, List<NameRecord> Names);

    /// <summary>A slice whose name rows the roll-forward deletes whatever the state of <c>agent-names</c> (an excluded session): ids only, no name text.</summary>
    private sealed record JournalPurged(string Month, string SliceId);

    private sealed record JournalFile
    {
        public int SchemaVersion { get; init; }

        public required List<JournalRow> Rows { get; init; }

        public required List<JournalDelete> Deleted { get; init; }

        public required Dictionary<string, List<string>> Sessions { get; init; }

        /// <summary>Null while <c>agent-names</c> was not given: a journal without a name part never deletes a name row.</summary>
        public List<JournalNames>? Names { get; init; }

        /// <summary>The sessions whose file list leaves the index (an excluded session). Null in a journal of a normal write.</summary>
        public List<string>? RemovedSessions { get; init; }

        /// <summary>The slices of an excluded session: the roll-forward deletes their name rows while <c>agent-names</c> is not given too. Null in a journal of a normal write.</summary>
        public List<JournalPurged>? PurgedSlices { get; init; }
    }

    private sealed record IndexEntry(string Month, string? Group, string? Session);

    private sealed class IndexFile
    {
        public int SchemaVersion { get; set; } = CurrentSchemaVersion;

        public Dictionary<string, IndexEntry> Entries { get; set; } = new(StringComparer.Ordinal);

        /// <summary>Per session key: the file group keys of every file read at the session's last write.</summary>
        public Dictionary<string, List<string>> Sessions { get; set; } = new(StringComparer.Ordinal);
    }
}
