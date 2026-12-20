using System.Collections.Generic;

namespace SessionInsights.Application.Snapshots;

/// <summary>One transcript file that a read opened, and how completely it was read (ADR-0008, amendment of #580).</summary>
/// <param name="FileKey">The file key of the slices of this file (<see cref="IContributionIdBuilder.FileKey"/>); the same text as <see cref="ContributionRecord.FileKey"/>.</param>
/// <param name="ReadKind">Whether the file was read completely.</param>
public sealed record FileRead(string FileKey, ReadKind ReadKind);

/// <summary>
/// What the writer read of one session: every file it opened, also a file that produced no slice. The store compares the list
/// with the file list that the month index keeps for the session. For Copilot CLI the list is <c>events.jsonl</c> only.
/// </summary>
/// <param name="Source">The source of the session.</param>
/// <param name="SessionId">The session id.</param>
/// <param name="ContinuationOnly">The session id exists in more than one project folder, so the read is written only when it reproduces or exceeds what is stored.</param>
/// <param name="Files">Every file that was read.</param>
public sealed record SessionRead(string Source, string SessionId, bool ContinuationOnly, IReadOnlyList<FileRead> Files);

/// <summary>Why a session was not written. A held session has one reason: the first that applies, in the order of this enum.</summary>
public enum HoldReason
{
    /// <summary>The month index keeps a file of the session that the read did not list (held for good).</summary>
    FileMissing,

    /// <summary>The read is incomplete and would drop or lower a stored slice or name count (held until a complete read).</summary>
    IncompleteWouldLower,

    /// <summary>The session id is in more than one project folder and the read does not reproduce or exceed what is stored.</summary>
    NotContinuation,

    /// <summary>A slice with stored name rows would be removed as stale while <c>agent-names</c> is not given.</summary>
    NamesKept,
}

/// <summary>A session that nothing was written for. Held in memory by the caller only; the store never stores it.</summary>
public sealed record HeldSession(string Source, string SessionId, HoldReason Reason);

/// <summary>The result of an upsert: the batch-level result, and the sessions held out of a batch that was otherwise written.</summary>
public sealed record SnapshotUpsertResult(SnapshotStoreResult Result, IReadOnlyList<HeldSession> Held);

/// <summary>Whether the files of the store can be read, as far as a reader needs to know.</summary>
public enum SnapshotHealth
{
    Ok,

    /// <summary>A month file exists and the month index is missing or cannot be read.</summary>
    IndexUnreadable,

    /// <summary>A journal is present and cannot be read.</summary>
    JournalUnreadable,
}

/// <summary>The stored rows and name rows, with a present journal laid over the month files in memory.</summary>
public sealed record SnapshotRead(IReadOnlyList<ContributionRecord> Rows, IReadOnlyList<NameRecord> Names, SnapshotHealth Health);
