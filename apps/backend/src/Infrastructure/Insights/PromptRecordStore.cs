using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Infrastructure.Snapshots;

namespace SessionInsights.Infrastructure.Insights;

/// <summary>
/// One prompt as a reader gives it: the fields of <see cref="PromptRecord"/> with the project itself in place of the hash and the
/// salt id, which the store makes inside its lock. <see cref="ProjectKey"/> is never stored.
/// </summary>
internal sealed record PromptDraft
{
    public required string Source { get; init; }

    public required string SessionId { get; init; }

    /// <summary>When the session started: what a delete watermark is compared with.</summary>
    public required DateTimeOffset SessionStartedAt { get; init; }

    public required string ProjectKey { get; init; }

    public required string PromptId { get; init; }

    public required int PromptIndex { get; init; }

    public required DateOnly Day { get; init; }

    public long? ContextTokens { get; init; }

    public int? PermissionWaits { get; init; }
}

internal enum InsightsWriteResult
{
    Written,
    NotGiven,

    /// <summary>A source folder flag is raised and the user has not confirmed it for this kind. No transcript may be read.</summary>
    FolderNotConfirmed,
    NewerVersion,
    UnreadableMonthFile,
    SaltUnavailable,
    FolderNotRestricted,
}

/// <summary>Whether the user confirmed a raised folder flag for an insights kind (finding F3 of the #596 amendment).</summary>
internal interface IInsightsFolderConfirmation
{
    bool IsConfirmed(string consentKind);
}

/// <summary>The production answer until the consent screen of these kinds stores a confirmation: nothing is confirmed.</summary>
internal sealed class NoInsightsFolderConfirmation : IInsightsFolderConfirmation
{
    public bool IsConfirmed(string consentKind) => false;
}

/// <summary>The project-hash salt of the insights kinds. A caller holds the lock of the writing kind.</summary>
internal interface IInsightsSalt
{
    /// <summary>The hasher, creating the salt when it may be created; null when writing is paused because of the salt.</summary>
    ProjectHasher? GetOrCreate();

    /// <summary>Deletes the temp files that a crash left.</summary>
    void DeleteLeftoverTemps();
}

/// <summary>
/// The store of the per-prompt records under <c>DataRoot\prompts\</c> (ADR-0021, amendment of #619). It writes only while the
/// consent gate says <c>prompt-records</c> is given, and it checks the folder flag itself, because the gate does not. The purge runs
/// in every state.
/// </summary>
internal sealed class PromptRecordStore
{
    private const string ConsentKind = InsightsConsentKinds.PromptRecords;

    private readonly IConsentGate consent;
    private readonly IOwnSessionsFolders folders;
    private readonly IInsightsFolderConfirmation confirmation;
    private readonly IInsightsSalt salt;
    private readonly TimeProvider time;
    private readonly JsonLinesKindStore<PromptRecord> files;

    public PromptRecordStore(
        IFileSystem fs,
        IOptions<SessionInsightsOptions> options,
        IConsentGate consent,
        ISnapshotFolderAccess access,
        IOwnSessionsFolders folders,
        IInsightsFolderConfirmation confirmation,
        IInsightsSalt salt,
        TimeProvider time,
        ILogger<PromptRecordStore> logger)
    {
        this.consent = consent;
        this.folders = folders;
        this.confirmation = confirmation;
        this.salt = salt;
        this.time = time;
        files = new(
            fs,
            access,
            options.Value.ResolveDataRoot(),
            new JsonLinesKind<PromptRecord>(
                OwnInsightsFiles.PromptsFolderName,
                OwnInsightsFiles.PromptsLockFileName,
                OwnInsightsFiles.PromptMonth,
                row => string.Join('\u001f', row.Source, row.SessionId, row.PromptId),
                row => row.Day,
                row => row is { Source.Length: > 0, SessionId.Length: > 0, PromptId.Length: > 0, SaltId.Length: > 0 }),
            logger);
    }

    /// <summary>The first day that retention keeps: 12 months back, by the local day.</summary>
    private DateOnly Cutoff => InsightsRetention.Cutoff(DateOnly.FromDateTime(time.GetLocalNow().DateTime));

    /// <summary>
    /// Why nothing may be read from a transcript or written now, or null. Without consent no file is touched.
    /// </summary>
    public InsightsWriteResult? Gate()
    {
        if (!consent.IsGiven(ConsentKind))
        {
            return InsightsWriteResult.NotGiven;
        }

        return folders.ReadSources().Flags.NeedsOwnSessionsConfirmation && !confirmation.IsConfirmed(ConsentKind)
            ? InsightsWriteResult.FolderNotConfirmed
            : null;
    }

    /// <summary>Upserts by (source, session id, prompt id). Rows already past retention are not stored.</summary>
    public async Task<InsightsWriteResult> UpsertAsync(IReadOnlyList<PromptDraft> drafts, CancellationToken cancellationToken)
    {
        // The fast path: a user who never gave consent costs no lock and no file.
        if (Gate() is { } stopped)
        {
            return stopped;
        }

        return await files.LockedAsync(() => Gate() ?? Upsert(drafts), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The salt at start: the temp files of a crash go first. Only start cleans them, because another kind creates the salt under
    /// its own lock and a grant would delete the temp file it is about to move.
    /// </summary>
    public Task StartSaltAsync(CancellationToken cancellationToken) => SaltAsync(cleanTemps: true, cancellationToken);

    /// <summary>
    /// The salt at a grant of this kind: created under the kind's lock when it may be. It reads no transcript, so a folder flag does
    /// not stop it. Without consent nothing is touched.
    /// </summary>
    public Task EnsureSaltAsync(CancellationToken cancellationToken) => SaltAsync(cleanTemps: false, cancellationToken);

    private async Task SaltAsync(bool cleanTemps, CancellationToken cancellationToken)
    {
        if (!consent.IsGiven(ConsentKind))
        {
            return;
        }

        await files.LockedAsync(
            () =>
            {
                if (cleanTemps)
                {
                    salt.DeleteLeftoverTemps();
                }

                return consent.IsGiven(ConsentKind) && salt.GetOrCreate() is not null;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The purge of rows older than 12 months. It runs without consent and in every pause, and creates nothing.</summary>
    public async Task PurgeAsync(CancellationToken cancellationToken)
    {
        if (!files.FolderExists)
        {
            return;
        }

        await files.LockedAsync(
            () =>
            {
                files.Purge(Cutoff);
                return true;
            },
            cancellationToken).ConfigureAwait(false);
    }

    private InsightsWriteResult Upsert(IReadOnlyList<PromptDraft> drafts)
    {
        var stored = files.Scan();
        if (stored.Any(month => month.State == MonthFileState.Newer))
        {
            return InsightsWriteResult.NewerVersion;
        }

        if (stored.Any(month => month.State == MonthFileState.Unreadable))
        {
            return InsightsWriteResult.UnreadableMonthFile;
        }

        var cutoff = Cutoff;
        var kept = drafts.Where(draft => draft.Day >= cutoff).ToList();
        if (kept.Count == 0)
        {
            return InsightsWriteResult.Written;
        }

        if (salt.GetOrCreate() is not { } hasher)
        {
            return InsightsWriteResult.SaltUnavailable;
        }

        if (!files.EnsureFolder())
        {
            return InsightsWriteResult.FolderNotRestricted;
        }

        files.Upsert(stored, [.. kept.Select(draft => Record(draft, hasher))]);
        return InsightsWriteResult.Written;
    }

    private static PromptRecord Record(PromptDraft draft, ProjectHasher hasher) => new()
    {
        Source = draft.Source,
        SessionId = draft.SessionId,
        ProjectHash = hasher.Hash(draft.ProjectKey),
        SaltId = hasher.SaltId,
        PromptId = draft.PromptId,
        PromptIndex = draft.PromptIndex,
        Day = draft.Day,
        ContextTokens = draft.ContextTokens,
        PermissionWaits = draft.PermissionWaits,
    };
}
