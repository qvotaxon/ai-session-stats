using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace SessionInsights.Application.Snapshots;

/// <summary>
/// What a write or a Clear of the store did. Any value other than <see cref="Written"/> from <c>UpsertAsync</c> wrote no row and
/// deleted no row, month file or name file; it may still remove leftover temp files or drop a stale <c>writing</c>-phase marker,
/// or a marker that cannot be read or has an unknown phase, before it stops. <see cref="ClearedWithoutAccessRule"/> is the one value that comes with deletes.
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

    /// <summary>
    /// Only from <c>ClearAsync</c>: the access rule of <c>snapshots/</c> could not be re-applied, and the Clear was done anyway (the
    /// watermark written, everything else deleted), because an erase must not depend on the rule.
    /// </summary>
    ClearedWithoutAccessRule,
}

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

/// <summary>
/// The store of usage-history rows (ADR-0008): month files and name files under <c>snapshots/</c>, a month index, a salt and a
/// lock. It writes only while <c>usage-history</c> is given (<see cref="IConsentGate"/>).
/// </summary>
public interface ISnapshotStore
{
    /// <summary>
    /// Reconciles a batch: a row of a complete read replaces the stored row, a row of an incomplete read never lowers one, a
    /// row not in the batch is not touched. A batch holds every slice of each transcript file it names, so that a complete
    /// read of a present file can replace the stored slices of that file that the read did not produce (the stale ones, for
    /// instance after a change of time zone); an incomplete read never deletes. <paramref name="names"/> are written only
    /// while <c>agent-names</c> is given. A batch built before the latest Clear is refused.
    /// </summary>
    Task<SnapshotStoreResult> UpsertAsync(
        IReadOnlyList<ContributionRecord> contributions,
        IReadOnlyList<NameRecord> names,
        DateTimeOffset builtAt,
        CancellationToken cancellationToken);

    /// <summary>The hasher of the stored salt; null when there is no usable salt.</summary>
    Task<ProjectHasher?> GetProjectHasherAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Called by the consent layer at a grant of <c>usage-history</c>. Creates the salt only at a first grant or at a grant
    /// after a withdrawal; never because <c>salt.json</c> is missing, after a lost record, or after a Clear.
    /// </summary>
    Task<GrantSaltResult> CreateSaltForGrantAsync(GrantFacts facts, CancellationToken cancellationToken);

    /// <summary>
    /// The deletes of a Clear: writes the Clear time to <c>cleared.json</c> (a later stored time stays), then deletes everything
    /// under <c>snapshots/</c> except <c>salt.json</c> and <c>cleared.json</c>. The order around it, the marker and the
    /// consent record are the Clear flow's.
    /// </summary>
    Task<SnapshotStoreResult> ClearAsync(DateTimeOffset clearedAt, CancellationToken cancellationToken);

    /// <summary>Deletes <c>snapshots/names/</c> only.</summary>
    Task DeleteNamesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The store's part of a withdrawal of <c>usage-history</c>: deletes the whole <c>snapshots/</c> folder, the marker
    /// <c>snapshots.clear-pending</c> and <c>snapshots.lock</c>. The consent files are the consent layer's.
    /// </summary>
    Task DeleteHistoryAsync(CancellationToken cancellationToken);
}
