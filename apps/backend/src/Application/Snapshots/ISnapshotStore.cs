using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace SessionInsights.Application.Snapshots;

/// <summary>
/// What a write, a recovery or a Clear of the store did. Any value other than <see cref="Written"/> from <c>UpsertAsync</c> or
/// <c>RecoverAsync</c> wrote no row and deleted no row, month file, name file or journal; it may still remove leftover temp files
/// before it stops. <see cref="Written"/> does not mean that every session was written: the sessions that were held are in the
/// result of <c>UpsertAsync</c>. <see cref="ClearedWithoutAccessRule"/> is the one value that comes with deletes.
/// </summary>
public enum SnapshotStoreResult
{
    Written,

    /// <summary><c>usage-history</c> is not given.</summary>
    NoConsent,

    /// <summary><c>salt.json</c> is missing while <c>usage-history</c> is given: writing is paused (ADR-0008, "The salt").</summary>
    SaltMissing,

    SaltUnreadable,

    /// <summary>A row of the batch was built with another salt than the stored one.</summary>
    SaltMismatch,

    /// <summary>The month index cannot be read, or is missing while month files exist.</summary>
    IndexUnreadable,

    /// <summary><c>cleared.json</c> exists and cannot be read, so the Clear watermark cannot be applied.</summary>
    WatermarkUnreadable,

    /// <summary>The user-only access rule of <c>snapshots/</c> could not be set.</summary>
    FolderNotRestricted,

    /// <summary>The batch was built before the latest Clear (ADR-0008, "The Clear").</summary>
    BatchBuiltBeforeClear,

    /// <summary>A slice of the batch has no <see cref="ContributionRecord.FileKey"/>, so its stale copies could never be replaced.</summary>
    SliceWithoutFileKey,

    /// <summary>A row of the batch belongs to a session that <c>sessionsRead</c> does not list, or to a file that its <c>SessionRead</c> does not list.</summary>
    SessionNotListed,

    /// <summary>A journal is present and cannot be read: writing is paused and nothing is deleted.</summary>
    JournalUnreadable,

    /// <summary>
    /// Only from <c>ClearAsync</c>: the access rule of <c>snapshots/</c> could not be re-applied, and the Clear was done anyway (the
    /// watermark written, everything else deleted), because an erase must not depend on the rule.
    /// </summary>
    ClearedWithoutAccessRule,

    /// <summary>
    /// <c>snapshots.clear-pending</c> exists: a Clear began and is not finished, so the store is paused until a retried Clear or the next
    /// start finishes it. Nothing was written or deleted.
    /// </summary>
    ClearPending,
}

public enum ClearedAtState
{
    /// <summary>There is no <c>cleared.json</c>, or no snapshots folder.</summary>
    Missing,

    Ok,

    /// <summary><c>cleared.json</c> exists and cannot be read.</summary>
    Unreadable,
}

/// <summary>The Clear time kept in <c>cleared.json</c>; <paramref name="At"/> is set only when <paramref name="State"/> is <see cref="ClearedAtState.Ok"/>.</summary>
public sealed record ClearedAtRead(ClearedAtState State, DateTimeOffset? At);

public enum ClearMarkerState
{
    /// <summary>There is no <c>snapshots.clear-pending</c>.</summary>
    Missing,

    Ok,

    /// <summary><c>snapshots.clear-pending</c> exists and cannot be read.</summary>
    Unreadable,
}

/// <summary>The Clear time kept in <c>snapshots.clear-pending</c>; <paramref name="At"/> is set only when <paramref name="State"/> is <see cref="ClearMarkerState.Ok"/>.</summary>
public sealed record ClearMarkerRead(ClearMarkerState State, DateTimeOffset? At);

/// <summary>What the consent layer knows about the record of <c>usage-history</c> at a grant (ADR-0008, "The salt").</summary>
/// <param name="HasGiveOrWithdrawAnswer">The record holds a <c>give</c> or <c>withdraw</c> answer for <c>usage-history</c>; a <c>decline</c> does not count.</param>
/// <param name="LatestGiveOrWithdrawIsWithdraw">The latest of those answers is a <c>withdraw</c>.</param>
/// <param name="ConsentFileRenamedAsideExists">A consent file renamed aside (<c>consents.unreadable-*.json</c>) exists.</param>
public sealed record GrantFacts(bool HasGiveOrWithdrawAnswer, bool LatestGiveOrWithdrawIsWithdraw, bool ConsentFileRenamedAsideExists);

public enum GrantSaltResult
{
    Created,

    /// <summary>A grant after a lost record, or one that finds data left over: no salt is created.</summary>
    NotCreated,

    FolderNotRestricted,
}

/// <summary>A session as the index names it: its source and its id (the store derives the hashed session key from them).</summary>
public sealed record SessionKeyRef(string Source, string SessionId);

/// <summary>
/// The store of usage-history rows (ADR-0008): month files and name files under <c>snapshots/</c>, a month index, a salt and a
/// lock. It writes only while <c>usage-history</c> is given (<see cref="IConsentGate"/>). That includes the pause of issue #657: while
/// a source folder flag is raised and not covered by the latest confirmation the gate answers false for <c>usage-history</c>, so an
/// upsert, a recovery, a removal and "start a new project key" all refuse and delete nothing; a journal stays and <c>Read</c> still
/// lays it over. Clear and withdraw do not ask the gate. A file that is provably somebody else's under one of the store's names is
/// not there for the store: it neither pauses the store nor counts as stored data, and a write that needs its name renames it first
/// (issue #695).
/// </summary>
public interface ISnapshotStore
{
    /// <summary>
    /// Reconciles a batch: a row of a complete read replaces the stored row, a row of an incomplete read never lowers one, a
    /// row of a session or file that the batch does not list is not touched. A batch holds every slice of each transcript
    /// file it lists in <paramref name="sessionsRead"/>, so that a complete read of a present file can replace the stored slices
    /// of that file that the read did not produce (the stale ones, for instance after a change of time zone); an incomplete
    /// read never deletes. A session that must not be written (<see cref="HoldReason"/>) is left as stored and named in the
    /// result; the other sessions of the batch are written as normal. <paramref name="names"/> are written only while
    /// <c>agent-names</c> is given. A batch built before the latest Clear is refused.
    /// </summary>
    Task<SnapshotUpsertResult> UpsertAsync(
        IReadOnlyList<ContributionRecord> contributions,
        IReadOnlyList<NameRecord> names,
        IReadOnlyList<SessionRead> sessionsRead,
        DateTimeOffset builtAt,
        CancellationToken cancellationToken);

    /// <summary>
    /// Recovery (ADR-0008, amendment of #580): rolls a present journal forward, then removes every index entry that has no row
    /// in the month files. It runs only while <c>usage-history</c> is given, the folder flag is not paused (issue #657: a pause makes it wait, and the journal stays) and the store is not paused, and is the caller's
    /// step 4 and 5 at start; every upsert also runs it before its first write. A result other than
    /// <see cref="SnapshotStoreResult.Written"/> means nothing was rolled forward and nothing was deleted.
    /// </summary>
    Task<SnapshotStoreResult> RecoverAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The rows and name rows with a present journal that can be read laid over the month files in memory, so that no state
    /// shows a partial write, also while writing is paused. Every reader uses this. Creates nothing.
    /// </summary>
    Task<SnapshotRead> ReadAsync(CancellationToken cancellationToken);

    /// <summary>The Clear time of <c>cleared.json</c>, read inside the store lock. Creates nothing: without a snapshots folder it answers Missing.</summary>
    Task<ClearedAtRead> ReadClearedAtAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The marker <c>snapshots.clear-pending</c>, read inside the store lock, so that a Clear that is still running is waited for and never
    /// reported as unfinished. Without a marker it answers Missing, opens no lock file and creates nothing; the marker is beside the
    /// snapshots folder and can exist without it.
    /// </summary>
    Task<ClearMarkerRead> ReadClearMarkerAsync(CancellationToken cancellationToken);

    /// <summary>The hasher of the stored salt; null when there is no usable salt.</summary>
    Task<ProjectHasher?> GetProjectHasherAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Called by the consent layer at a grant of <c>usage-history</c>. Creates the salt only at a first grant or at a grant
    /// after a withdrawal; never because <c>salt.json</c> is missing, after a lost record, or after a Clear. The only other
    /// salt source is the user's own action (<see cref="IUsageHistoryProjectKey"/>).
    /// </summary>
    Task<GrantSaltResult> CreateSaltForGrantAsync(GrantFacts facts, CancellationToken cancellationToken);

    /// <summary>
    /// Steps (3) and (4) of a Clear only: writes the Clear time to <c>cleared.json</c> (a later stored time stays), then deletes
    /// the app's own files under <c>snapshots/</c> except <c>salt.json</c> and <c>cleared.json</c>; every other file stays (issue #695).
    /// The order around it, the marker and the consent record are the Clear flow's.
    /// </summary>
    Task<SnapshotStoreResult> ClearAsync(DateTimeOffset clearedAt, CancellationToken cancellationToken);

    /// <summary>
    /// Removes the sessions that the index excludes (ADR-0008 and #552): every row, session total, name row and slice index entry of
    /// them and their file lists, whether or not a session is held, in one journalled write. Runs only while <c>usage-history</c> is
    /// given and the store is not paused; a pause (also the folder flag pause of issue #657) or a missing consent deletes nothing, so the excluded sessions that are already stored stay stored until the pause ends. Writes nothing when nothing is stored for
    /// those sessions. The name rows go whatever the state of <c>agent-names</c>.
    /// </summary>
    Task<SnapshotStoreResult> RemoveSessionsAsync(IReadOnlyList<SessionKeyRef> sessions, CancellationToken cancellationToken);

    /// <summary>Deletes the app's own files in <c>snapshots/names/</c> and the name parts of the journal; the folder goes when nothing is left in it.</summary>
    Task DeleteNamesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The store's part of a withdrawal of <c>usage-history</c>: deletes the app's own files under <c>snapshots/</c>, a folder of the
    /// store when nothing is left in it, the marker <c>snapshots.clear-pending</c> and <c>snapshots.lock</c>. A file that the app did not
    /// write stays (issue #695). A file of ours that cannot be deleted makes the call throw after the others are deleted, before the
    /// marker and the lock. The consent files are the consent layer's.
    /// </summary>
    Task DeleteHistoryAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Runs <paramref name="body"/> while holding the store lock, so that the start-up of the consent layer and a withdrawal read the
    /// consent state and delete or recover under one hold (ADR-0008, "Durable writes, pauses and the start order"). The steps do not
    /// take the lock again.
    /// </summary>
    Task RunExclusiveAsync(Action<IExclusiveSteps> body, CancellationToken cancellationToken);

    /// <summary>
    /// One consistent cut for the user's export (#553): the rows and name rows of <see cref="ReadAsync"/> and the files that the store
    /// finds unreadable, read under the same in-process gate and file lock as a write, a Clear or a withdrawal, so the export never shows
    /// a mix of two states. <paramref name="alongside"/> runs inside that hold, so the caller can read the files beside the snapshots
    /// folder in the same cut. It writes nothing and creates nothing that it does not remove again.
    /// <para>
    /// <paramref name="alongside"/> is synchronous and must not call <see cref="ISnapshotStore"/>, the consent service or
    /// <see cref="IUsageHistoryClear"/>: the gate is not re-entrant, so such a call never returns.
    /// </para>
    /// </summary>
    Task<T> ReadForExportAsync<T>(Func<SnapshotExportRead, T> alongside, CancellationToken cancellationToken);
}

/// <summary>The steps of the store that the consent layer runs while it holds the store lock (<see cref="ISnapshotStore.RunExclusiveAsync"/>).</summary>
public interface IExclusiveSteps
{
    /// <summary>Recovery (see <see cref="ISnapshotStore.RecoverAsync"/>), without taking the lock again.</summary>
    SnapshotStoreResult Recover();

    /// <summary>Deletes the history (see <see cref="ISnapshotStore.DeleteHistoryAsync"/>), without taking the lock again.</summary>
    void DeleteHistory();

    /// <summary>The salt step of a grant (see <see cref="ISnapshotStore.CreateSaltForGrantAsync"/>), without taking the lock again.</summary>
    GrantSaltResult CreateSaltForGrant(GrantFacts facts);

    /// <summary>
    /// The user's action "start a new project key" (<see cref="IUsageHistoryProjectKey"/>), without taking the lock again. Refuses (<see cref="NewProjectKeyResult.NotGiven"/>, also while the folder flag pause of issue #657 lasts) unless
    /// <c>usage-history</c> is given and <c>salt.json</c> is missing. It first keeps both watermark copies: <c>cleared.json</c> is written
    /// from <paramref name="consentClearedAt"/> when it is missing, and raised to it when that is strictly later; it is never lowered or
    /// deleted. Then it writes the salt. It returns every outcome except <see cref="NewProjectKeyResult.Failed"/>, which the caller
    /// derives from an exception.
    /// </summary>
    NewProjectKeyResult StartNewProjectKey(DateTimeOffset? consentClearedAt);

    /// <summary>True when names are left to delete: a names folder with a file of ours or nothing in it, or name parts in a readable journal. An unreadable journal does not count.</summary>
    bool HasNameData();

    /// <summary>True when a journal that cannot be read was last written before <paramref name="instant"/>: it belongs to a withdrawal recorded at that instant and not finished.</summary>
    bool HasUnreadableJournalWrittenBefore(DateTimeOffset instant);

    /// <summary>
    /// Deletes the names (see <see cref="ISnapshotStore.DeleteNamesAsync"/>), without taking the lock again. A journal that cannot be read is
    /// deleted whole only when <paramref name="deleteUnreadableJournal"/> is true; a withdrawal always passes true.
    /// </summary>
    void DeleteNames(bool deleteUnreadableJournal);

    /// <summary>The body reports that it wrote into the data root (the consent record): the lock file of this call is then kept.</summary>
    void MarkWritten();

    /// <summary>Reads <c>snapshots.clear-pending</c>. A file that cannot be parsed reads as unreadable; this never throws for a bad format.</summary>
    ClearMarkerRead ReadClearMarker();

    /// <summary>Writes <c>snapshots.clear-pending</c> (the Clear time only): temp, flush to disk, replace. The temp file sits in the data root.</summary>
    void WriteClearMarker(DateTimeOffset at);

    /// <summary>Steps (3) and (4) of a Clear (see <see cref="ISnapshotStore.ClearAsync"/>), without taking the lock again. Not paused by the marker.</summary>
    SnapshotStoreResult ClearData(DateTimeOffset at);

    /// <summary>Deletes <c>snapshots.clear-pending</c> and a leftover temp file of it.</summary>
    void DeleteClearMarker();

    /// <summary>True when <c>snapshots/</c> holds something of ours: a file of the app's own, or an empty store folder. A folder with only other files does not count.</summary>
    bool HasSnapshotsFolder();
}

/// <summary>A file of the store as text: its leaf name (relative to <c>snapshots/</c> where it sits under it) and its text; <paramref name="Text"/> is null when its bytes could not be read.</summary>
public sealed record StoreFileText(string Name, string? Text);

/// <summary>What <see cref="ISnapshotStore.ReadForExportAsync{T}"/> reads in one cut.</summary>
/// <param name="Read">What <see cref="ISnapshotStore.ReadAsync"/> returns.</param>
/// <param name="UnreadableFiles">The index and the journal, each when it exists and the store cannot read it.</param>
/// <param name="OtherFiles">Other stored files that no other field holds whole.</param>
public sealed record SnapshotExportRead(SnapshotRead Read, IReadOnlyList<StoreFileText> UnreadableFiles, IReadOnlyList<StoreFileText> OtherFiles);
