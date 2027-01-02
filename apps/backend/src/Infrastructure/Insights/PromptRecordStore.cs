using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Infrastructure.Consent;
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

    /// <summary>The start-up of the consent layer did not run to the end: nothing is written until the next start.</summary>
    StartupUnfinished,

    /// <summary>A per-kind delete did not finish: nothing is written until it has.</summary>
    DeletePending,

    /// <summary>The delete of a withdrawal did not complete: nothing of the kind is read or written until it has.</summary>
    WithdrawPending,

    /// <summary>A copy of the delete watermark cannot be read or rewritten: nothing is re-added.</summary>
    WatermarkUnreadable,
}

/// <summary>A session a reader can give prompts of, from a transcript that is still present.</summary>
internal sealed record PromptSession(string Source, string SessionId, DateTimeOffset StartedAt);

/// <summary>
/// What back-fill reads from (the readers of #254). It lists sessions before it reads them, so that every gate and the delete
/// watermark come before a transcript is read.
/// </summary>
internal interface IPromptHistoryReader
{
    IReadOnlyList<PromptSession> ListSessions();

    IReadOnlyList<PromptDraft> Read(PromptSession session);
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

    /// <summary>The user's action "start a new salt".</summary>
    ProjectHasher? StartNew();
}

/// <summary>
/// The store of the per-prompt records under <c>DataRoot\prompts\</c> (ADR-0021, amendment of #619). It writes only while the
/// consent gate says <c>prompt-records</c> is given, and it checks the folder flag itself, because the gate does not. The purge,
/// the per-kind delete and the export run in every pause. The lock order is the lock of this kind, then the consent lock.
/// </summary>
internal sealed class PromptRecordStore : IPromptRecordStore
{
    private const string ConsentKind = InsightsConsentKinds.PromptRecords;
    private const int CurrentSchemaVersion = 1;
    private const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
    private const int SharingViolation = unchecked((int)0x80070020);
    private const int LockViolation = unchecked((int)0x80070021);

    private readonly IFileSystem fs;
    private readonly string root;
    private readonly IConsentGate consent;
    private readonly IOwnSessionsFolders folders;
    private readonly IInsightsFolderConfirmation confirmation;
    private readonly IInsightsSalt salt;
    private readonly IInsightsConsent answers;
    private readonly ConsentStore record;
    private readonly TimeProvider time;
    private readonly ILogger<PromptRecordStore> logger;
    private readonly ConsentStartupState startup;
    private readonly JsonLinesKindStore<PromptRecord> files;
    private readonly InsightsSaltRemoval saltRemoval;

    public PromptRecordStore(
        IFileSystem fs,
        IOptions<SessionInsightsOptions> options,
        IConsentGate consent,
        ISnapshotFolderAccess access,
        IOwnSessionsFolders folders,
        IInsightsFolderConfirmation confirmation,
        IInsightsSalt salt,
        IInsightsConsent answers,
        ConsentStore record,
        ConsentStartupState startup,
        TimeProvider time,
        ILogger<PromptRecordStore> logger,
        InsightsLocks? locks = null)
    {
        this.startup = startup;
        this.fs = fs;
        this.consent = consent;
        this.folders = folders;
        this.confirmation = confirmation;
        this.salt = salt;
        this.answers = answers;
        this.record = record;
        this.time = time;
        this.logger = logger;
        root = options.Value.ResolveDataRoot();

        // The container gives every store the one instance. Without it the store is the only one, as in a test of this kind alone.
        locks ??= new InsightsLocks(fs, options, NullLogger<InsightsLocks>.Instance);
        files = new(
            fs,
            access,
            root,
            new JsonLinesKind<PromptRecord>(
                OwnInsightsFiles.PromptsFolderName,
                OwnInsightsFiles.PromptMonth,
                Key,
                row => row.Day,
                row => row is { Source.Length: > 0, SessionId.Length: > 0, PromptId.Length: > 0, SaltId.Length: > 0 }),
            locks.Prompts,
            logger);

        // Made here, so that the removal can never run on other locks than this store.
        saltRemoval = new(fs, root, consent, record, locks, logger);
    }

    private enum TimeState
    {
        Missing,
        Ok,
        Unreadable,
    }

    /// <summary>The first day that retention keeps: 12 months back, by the local day.</summary>
    private DateOnly Cutoff => InsightsRetention.Cutoff(DateOnly.FromDateTime(time.GetLocalNow().DateTime));

    private string MarkerPath => fs.Path.Combine(root, OwnInsightsFiles.PromptsDeleteMarkerFileName);

    private string WithdrawDonePath => fs.Path.Combine(root, OwnInsightsFiles.PromptsWithdrawDoneFileName);

    private string ClearedPath => fs.Path.Combine(files.Folder, OwnInsightsFiles.ClearedFileName);

    /// <summary>
    /// Why nothing may be read from a transcript or written now because of the consent, the folder flag or a pending withdrawal, or
    /// null. Without consent no file is touched.
    /// </summary>
    public InsightsWriteResult? Gate()
    {
        if (!consent.IsGiven(ConsentKind))
        {
            return InsightsWriteResult.NotGiven;
        }

        // As the usage history writer: nothing is written next to data that the consent start-up had still to recover or delete.
        if (!startup.Finished)
        {
            return InsightsWriteResult.StartupUnfinished;
        }

        if (folders.ReadSources().Flags.NeedsOwnSessionsConfirmation && !confirmation.IsConfirmed(ConsentKind))
        {
            return InsightsWriteResult.FolderNotConfirmed;
        }

        return Withdrawal().Pending ? InsightsWriteResult.WithdrawPending : null;
    }

    /// <summary>
    /// Upserts by (source, session id, prompt id). Rows past retention and rows of sessions that started before the delete
    /// watermark are not stored.
    /// </summary>
    public async Task<InsightsWriteResult> UpsertAsync(IReadOnlyList<PromptDraft> drafts, CancellationToken cancellationToken)
    {
        // The fast path: a user who never gave consent costs no lock and no file.
        if (Gate() is { } stopped)
        {
            return stopped;
        }

        return await files.LockedAsync(
            async () =>
            {
                var ready = await PrepareAsync(cancellationToken).ConfigureAwait(false);
                // Again, because the consent may have changed while PrepareAsync waited.
                return ready.Stopped ?? Gate() ?? Write(ready, drafts);
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Back-fill at the grant and at start (#626, Scope 4): the sessions of transcripts still present that started after the delete
    /// watermark. Nothing is listed or read while any pause holds.
    /// </summary>
    public async Task<InsightsWriteResult> BackfillAsync(IPromptHistoryReader reader, CancellationToken cancellationToken)
    {
        if (Gate() is { } stopped)
        {
            return stopped;
        }

        return await files.LockedAsync(
            async () =>
            {
                var ready = await PrepareAsync(cancellationToken).ConfigureAwait(false);
                if (ready.Stopped is { } paused)
                {
                    return paused;
                }

                var drafts = new List<PromptDraft>();
                foreach (var session in reader.ListSessions().Where(s => IsAfter(s.StartedAt, ready.Watermark)))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (Gate() is { } now)
                    {
                        return now;
                    }

                    try
                    {
                        drafts.AddRange(reader.Read(session));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // A transcript that went away or is locked costs that session only; its name and path are not logged.
                        logger.LogWarning("A transcript was skipped by back-fill ({ExceptionType})", ex.GetType().Name);
                    }
                }

                // Again, because the consent or the folder flag may have changed during the last read.
                return Gate() ?? Write(ready, drafts);
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// At start: first an unfinished withdrawal is completed, also when the consent start-up did not finish. Then, for a kind that is
    /// neither withdrawn nor pending, an interrupted delete is repeated, whatever the consent state. While the kind is given, the
    /// watermark copies are then made equal, the temp files of a crashed salt creation go and the salt is created when it may be.
    /// Only start cleans those temp files, because another kind creates the salt under its own lock.
    /// </summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var temp = WithdrawDonePath + OwnInsightsFiles.TempSuffix;
        if ((fs.File.Exists(temp) || NeedsCompletion()) && !await files.LockedAsync(
            async () =>
            {
                DeleteLeftover(temp);
                return await CompleteWithdrawalAsync(cancellationToken).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        if (!startup.Finished || (!consent.IsGiven(ConsentKind) && !fs.File.Exists(MarkerPath)))
        {
            return;
        }

        await files.LockedAsync(
            async () =>
            {
                // Again, because a withdrawal may have been recorded since: its marker is never replayed.
                var withdrawal = Withdrawal();
                if (withdrawal.Withdrawn || withdrawal.Pending)
                {
                    return true;
                }

                await FinishDeleteAsync(cancellationToken).ConfigureAwait(false);
                if (consent.IsGiven(ConsentKind))
                {
                    await ReconcileAsync(cancellationToken).ConfigureAwait(false);
                    salt.DeleteLeftoverTemps();
                    if (consent.IsGiven(ConsentKind))
                    {
                        salt.GetOrCreate();
                    }
                }

                return true;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// At a grant of this kind: an unfinished withdrawal is completed, and only then the same as at start, without the temp files. It
    /// reads no transcript, so a folder flag does not stop it.
    /// </summary>
    public async Task GrantAsync(CancellationToken cancellationToken)
    {
        if (!NeedsCompletion() && (!startup.Finished || !consent.IsGiven(ConsentKind)))
        {
            return;
        }

        await files.LockedAsync(
            async () =>
            {
                if (await CompleteWithdrawalAsync(cancellationToken).ConfigureAwait(false)
                    && startup.Finished
                    && consent.IsGiven(ConsentKind)
                    && await FinishDeleteAsync(cancellationToken).ConfigureAwait(false))
                {
                    await PrepareGrantAsync(cancellationToken).ConfigureAwait(false);
                }

                return true;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The user's action "start a new salt", only while the kind is given. False when nothing was done.</summary>
    public async Task<bool> StartNewSaltAsync(CancellationToken cancellationToken)
    {
        if (!startup.Finished || !consent.IsGiven(ConsentKind) || Withdrawal().Pending)
        {
            return false;
        }

        return await files.LockedAsync(
            () => consent.IsGiven(ConsentKind) && !Withdrawal().Pending && salt.StartNew() is not null,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The daily run, hosted by a later issue: a pending withdrawal is completed, with the grant work when the kind is given again,
    /// and then the purge. It never replays the marker of a per-kind delete.
    /// </summary>
    public async Task DailyAsync(CancellationToken cancellationToken)
    {
        if (NeedsCompletion())
        {
            await files.LockedAsync(
                async () =>
                {
                    var pending = Withdrawal().Pending;
                    if (await CompleteWithdrawalAsync(cancellationToken).ConfigureAwait(false)
                        && pending
                        && startup.Finished
                        && consent.IsGiven(ConsentKind))
                    {
                        await PrepareGrantAsync(cancellationToken).ConfigureAwait(false);
                    }

                    return true;
                },
                cancellationToken).ConfigureAwait(false);
        }

        await PurgeAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The purge of rows older than 12 months. It runs without consent and in every pause, and creates nothing when there is nothing
    /// to remove. It ends with the salt rule, because the purge can remove the last data.
    /// </summary>
    public async Task PurgeAsync(CancellationToken cancellationToken)
    {
        if (files.FolderExists)
        {
            await files.LockedAsync(
                () =>
                {
                    files.Purge(Cutoff);
                    return true;
                },
                cancellationToken).ConfigureAwait(false);
        }

        await saltRemoval.RunAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The per-kind delete without withdrawing the consent (#626, Scope 5): marker, both watermark copies, month and temp files,
    /// marker. What is left undone keeps the marker, and the call throws; the next start or write repeats it. Without an answer that
    /// gives consent and without a folder there is nothing to delete and nothing is created, unless the consent record cannot be read
    /// or a copy of it was renamed aside: the delete time is then recorded (#901). Not covered (#903): once those copies are removed,
    /// a lost record looks like one that never existed. A pending withdrawal is completed first; a withdrawn kind then stops there,
    /// with no marker and no watermark.
    /// </summary>
    public async Task<InsightsDeletion> DeleteAsync(CancellationToken cancellationToken)
    {
        // One read decides: a second look could find unreadable what the first could read.
        var consents = record.Load();
        var withdrawal = KindWithdrawal.Of(consents, ConsentKind, ReadWithdrawDone());

        // A new text that is pending or declined is no withdrawal (HasConsent): the delete time is then recorded also while nothing is
        // stored, so that back-fill brings nothing back once the text is accepted.
        if (!NeedsCompletion(withdrawal)
            && (withdrawal.Withdrawn
                || (!withdrawal.HasConsent && !AnswerUnknown(consents) && !consent.IsGiven(ConsentKind)
                    && !files.FolderExists && !fs.File.Exists(MarkerPath))))
        {
            await saltRemoval.RunAsync(cancellationToken).ConfigureAwait(false);
            return InsightsDeletion.Complete;
        }

        var done = await files.LockedAsync(
            async () =>
            {
                if (!await CompleteWithdrawalAsync(cancellationToken).ConfigureAwait(false))
                {
                    return false;
                }

                // The completion also returns true for a record it could not read, so month files of a withdrawn kind can remain.
                if (Withdrawal().Withdrawn)
                {
                    return !files.HoldsOwnFiles();
                }

                var at = ClearInstant.CeilToMillisecond(time.GetUtcNow());
                if (ReadTime(MarkerPath, out var pending) == TimeState.Ok && pending > at)
                {
                    at = pending;
                }

                WriteTime(MarkerPath, at);
                return await DeleteUpToAsync(at, cancellationToken).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);
        if (!done)
        {
            throw new IOException("The delete is not complete: its data or its time could not be handled.");
        }

        // The lock of this kind is released: the salt rule takes all three.
        await saltRemoval.RunAsync(cancellationToken).ConfigureAwait(false);
        return InsightsDeletion.Complete;
    }

    /// <summary>
    /// The delete of a withdrawal (#627), in every pause. It takes no lock when there is nothing to do, and throws when the delete
    /// did not complete: the kind then stays pending. It also throws while month files remain and the consent record cannot be read
    /// or shows the kind as withdrawn or its delete as pending: a record that is in use looks like one without a withdrawal.
    /// </summary>
    public async Task<InsightsDeletion> WithdrawDeleteAsync(CancellationToken cancellationToken)
    {
        if ((NeedsCompletion()
                && !await files.LockedAsync(() => CompleteWithdrawalAsync(cancellationToken), cancellationToken).ConfigureAwait(false))
            || MayHoldWithdrawnFiles())
        {
            throw new IOException("The delete of the withdrawal is not complete.");
        }

        // The lock of this kind is released: the salt rule takes all three.
        await saltRemoval.RunAsync(cancellationToken).ConfigureAwait(false);
        return InsightsDeletion.Complete;
    }

    public async Task<InsightsRead<PromptRecord>> ReadAsync(string source, InsightsDayRange days, CancellationToken cancellationToken)
    {
        var all = await ExportAsync(cancellationToken).ConfigureAwait(false);
        return all.IsRefused
            ? all
            : InsightsRead<PromptRecord>.Of([.. all.Rows.Where(r => r.Source == source && r.Day >= days.From && r.Day <= days.To)]);
    }

    /// <summary>Every row that can be read, once each. It runs in every pause, but refuses while a withdrawal is pending.</summary>
    public async Task<InsightsRead<PromptRecord>> ExportAsync(CancellationToken cancellationToken)
    {
        // Before the folder shortcut: a pending kind is never answered with an empty list.
        if (Withdrawal().Pending)
        {
            return InsightsRead<PromptRecord>.Refused(InsightsRefusal.WithdrawPending);
        }

        if (!files.FolderExists)
        {
            return InsightsRead<PromptRecord>.Of([]);
        }

        return await files.LockedAsync(
            () => Withdrawal().Pending
                ? InsightsRead<PromptRecord>.Refused(InsightsRefusal.WithdrawPending)
                : InsightsRead<PromptRecord>.Of(Rows(files.Scan())),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The user's export as one JSON document (#626, Scope 9): the stored fields, the user's own answers for this kind and, as text,
    /// the month files that could not be read as rows. No summary, and never the salt. While a withdrawal is pending it names the
    /// data as pending deletion and reads none of it.
    /// </summary>
    public async Task<JsonObject> BuildExportAsync(CancellationToken cancellationToken)
    {
        if (Withdrawal().Pending)
        {
            return PendingExport();
        }

        if (!files.FolderExists)
        {
            return Export([]);
        }

        return await files.LockedAsync(() => Withdrawal().Pending ? PendingExport() : Export(files.Scan()), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// The time in <c>prompts.withdraw-done</c>, or null when there is no readable record: missing, damaged, in use or provably
    /// somebody else's. Other fields are ignored, so that a record of a newer version still counts.
    /// </summary>
    internal DateTimeOffset? ReadWithdrawDone() => ReadWithdrawDone(out _);

    private DateTimeOffset? ReadWithdrawDone(out bool inUse)
    {
        inUse = false;
        if (!fs.File.Exists(WithdrawDonePath) || InsightsFiles.IsForeign(fs, WithdrawDonePath, OwnInsightsFiles.WithdrawDone))
        {
            return null;
        }

        try
        {
            // A repeated property would otherwise throw only at the first access, past the catch below.
            var node = JsonNode.Parse(fs.File.ReadAllText(WithdrawDonePath), documentOptions: new() { AllowDuplicateProperties = false })!;
            return DateTimeOffset.TryParse(
                (string?)node.AsObject()["withdrawnAt"], CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at)
                    ? at
                    : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException or NullReferenceException)
        {
            inUse = IsInUse(ex);
            return null;
        }
    }

    /// <summary>Writes the time of a completed withdrawal, and nothing else.</summary>
    internal void WriteWithdrawDone(DateTimeOffset withdrawnAt)
    {
        var text = new JsonObject { ["withdrawnAt"] = KindWithdrawal.Text(withdrawnAt) }.ToJsonString();
        InsightsFiles.WriteAtomic(fs, logger, WithdrawDonePath, text, OwnInsightsFiles.WithdrawDone);
    }

    private static bool IsInUse(Exception ex) => ex is IOException { HResult: SharingViolation or LockViolation };

    private KindWithdrawal Withdrawal() => KindWithdrawal.Of(record.Load(), ConsentKind, ReadWithdrawDone());

    /// <summary>A look without the lock, so that a user with nothing to delete gets no lock file.</summary>
    private bool NeedsCompletion() => NeedsCompletion(Withdrawal());

    private bool NeedsCompletion(KindWithdrawal withdrawal) =>
        withdrawal.Pending || (withdrawal.Withdrawn && HoldsLeftovers());

    /// <summary>Month files remain, and the consent record cannot be read or shows the kind as withdrawn or its delete as pending.</summary>
    private bool MayHoldWithdrawnFiles()
    {
        if (!files.HoldsOwnFiles())
        {
            return false;
        }

        var consents = record.Load();
        var withdrawal = KindWithdrawal.Of(consents, ConsentKind, ReadWithdrawDone());
        return consents.Health == ConsentFileHealth.Unreadable || withdrawal.Withdrawn || withdrawal.Pending;
    }

    /// <summary>
    /// Unreadable, or lost with a copy renamed aside, whatever record stands there now: whether the kind was given is then unknown.
    /// The caller has loaded the record before this looks for copies, so a rename in between is seen in one of the two.
    /// </summary>
    private bool AnswerUnknown(ConsentRecord consents) =>
        consents.Health == ConsentFileHealth.Unreadable || record.AsideFiles().Count > 0;

    private bool HoldsLeftovers() =>
        files.HoldsOwnFiles()
        || IsOwnWatermarkFile(MarkerPath)
        || IsOwnWatermarkFile(MarkerPath + OwnInsightsFiles.TempSuffix)
        || IsOwnWatermarkFile(ClearedPath)
        || IsOwnWatermarkFile(ClearedPath + OwnInsightsFiles.TempSuffix)
        || record.Load().ReadClearedAt(ConsentKind).State != ConsentTimeState.None;

    private bool IsOwnWatermarkFile(string path) => fs.File.Exists(path) && !InsightsFiles.IsForeign(fs, path, OwnInsightsFiles.Watermark);

    private void DeleteOwnWatermarkFile(string path)
    {
        if (IsOwnWatermarkFile(path))
        {
            fs.File.Delete(path);
        }
    }

    private void DeleteLeftover(string temp)
    {
        try
        {
            if (fs.File.Exists(temp) && !InsightsFiles.IsForeign(fs, temp, OwnInsightsFiles.WithdrawDone))
            {
                fs.File.Delete(temp);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("A leftover temp file could not be deleted ({ExceptionType})", ex.GetType().Name);
        }
    }

    /// <summary>
    /// Completes a pending withdrawal, or deletes what is left of a withdrawn kind; the caller holds the lock of the kind. False when
    /// it did not finish: the record is then not written, so the kind stays pending. Without a give after the withdrawal nothing may
    /// delay the delete; with one, the time of a later per-kind delete is kept, and a file that is in use postpones everything.
    /// </summary>
    private async Task<bool> CompleteWithdrawalAsync(CancellationToken cancellationToken)
    {
        try
        {
            // One read decides: a second look could find free what the first could not read.
            var done = ReadWithdrawDone(out var doneInUse);
            var withdrawal = KindWithdrawal.Of(record.Load(), ConsentKind, done);
            if (withdrawal.WithdrawnAt is not { } withdrawnAt || !(withdrawal.Pending || (withdrawal.Withdrawn && HoldsLeftovers())))
            {
                return true;
            }

            var keepLater = withdrawal.GiveFollows;
            var timeNotMoved = false;
            if (keepLater)
            {
                var marker = ReadTime(MarkerPath, out var markerAt, out var markerInUse);
                ReadTime(ClearedPath, out _, out var clearedInUse);
                if (doneInUse || markerInUse || clearedInUse)
                {
                    logger.LogWarning("The delete of a withdrawal waits: a file is in use");
                    return false;
                }

                timeNotMoved = marker == TimeState.Ok && markerAt > withdrawnAt
                    && !await MoveTimeToCopiesAsync(markerAt, cancellationToken).ConfigureAwait(false);
            }

            // Before the exit below: withdrawn rows go, whatever happens to the times.
            files.DeleteMonthFiles();
            if (timeNotMoved)
            {
                logger.LogWarning("The delete of a withdrawal is not complete: the delete time could not be stored");
                return false;
            }

            // A copy stays only when a give follows and its time is later: it then comes from a per-kind delete after that give.
            var consents = record.Load();
            if (consents.Health == ConsentFileHealth.Unreadable)
            {
                return false;
            }

            var copy = consents.ReadClearedAt(ConsentKind);
            if (copy.State != ConsentTimeState.None
                && !(keepLater && copy.At > withdrawnAt)
                && !await answers.RemoveClearedAtAsync(ConsentKind, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            var local = ReadTime(ClearedPath, out var localAt, out var localInUse);
            if (keepLater && localInUse)
            {
                return false;
            }

            if (local != TimeState.Missing && !(keepLater && local == TimeState.Ok && localAt > withdrawnAt))
            {
                fs.File.Delete(ClearedPath);
            }

            DeleteOwnWatermarkFile(ClearedPath + OwnInsightsFiles.TempSuffix);
            DeleteOwnWatermarkFile(MarkerPath);
            DeleteOwnWatermarkFile(MarkerPath + OwnInsightsFiles.TempSuffix);
            files.TryDeleteEmptyFolder();

            // Last, and the time as the consent record holds it, never one of a clock.
            WriteWithdrawDone(withdrawnAt);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("The delete of a withdrawal is not complete ({ExceptionType})", ex.GetType().Name);
            return false;
        }
    }

    /// <summary>Writes a delete time to both watermark copies. True when at least one holds it.</summary>
    private async Task<bool> MoveTimeToCopiesAsync(DateTimeOffset at, CancellationToken cancellationToken)
    {
        var held = false;
        try
        {
            held = await answers.SetClearedAtAsync(ConsentKind, at, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("A copy of the delete time could not be written ({ExceptionType})", ex.GetType().Name);
        }

        try
        {
            if (files.EnsureFolder())
            {
                if (!(ReadTime(ClearedPath, out var stored) == TimeState.Ok && stored > at))
                {
                    WriteTime(ClearedPath, at);
                }

                held = true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("A copy of the delete time could not be written ({ExceptionType})", ex.GetType().Name);
        }

        return held;
    }

    /// <summary>What a grant does for a given kind, after its delete marker: the watermark copies are made equal and the salt made.</summary>
    private async Task PrepareGrantAsync(CancellationToken cancellationToken)
    {
        await ReconcileAsync(cancellationToken).ConfigureAwait(false);
        if (consent.IsGiven(ConsentKind))
        {
            salt.GetOrCreate();
        }
    }

    private JsonObject PendingExport()
    {
        var document = Export([]);
        document["deletionPending"] = true;
        return document;
    }

    private static string Key(PromptRecord row) => string.Join('\u001f', row.Source, row.SessionId, row.PromptId);

    private static bool IsAfter(DateTimeOffset started, DateTimeOffset? watermark) => watermark is null || started > watermark;

    /// <summary>A crash in a move between months can leave a row twice.</summary>
    private static List<PromptRecord> Rows(IReadOnlyList<MonthFileRead<PromptRecord>> months) =>
    [
        .. months.SelectMany(month => month.Rows)
            .GroupBy(Key, StringComparer.Ordinal)
            .Select(group => group.Last())
            .OrderBy(row => row.Day)
            .ThenBy(row => row.SessionId, StringComparer.Ordinal)
            .ThenBy(row => row.PromptIndex),
    ];

    private JsonObject Export(IReadOnlyList<MonthFileRead<PromptRecord>> months)
    {
        var consents = record.Load();
        var unreadable = months.Where(month => month.State != MonthFileState.Ok).Select(month => (JsonNode)new JsonObject
        {
            ["name"] = fs.Path.GetFileName(month.Path),
            ["text"] = TextOf(month.Path),
        });
        return new JsonObject
        {
            ["exportedAt"] = time.GetUtcNow().UtcDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture),
            ["schemaVersion"] = CurrentSchemaVersion,
            ["consent"] = consents.Health == ConsentFileHealth.Ok ? consents.Root["kinds"]?[ConsentKind]?.DeepClone() : null,
            ["consentRecordUnreadable"] = consents.Health == ConsentFileHealth.Unreadable,
            ["rows"] = new JsonArray([.. Rows(months).Select(row => JsonSerializer.SerializeToNode(row, SnapshotJson.Options))]),
            ["unreadableFiles"] = new JsonArray([.. unreadable]),
        };
    }

    private string? TextOf(string path)
    {
        try
        {
            return fs.File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Every pause in turn, before anything is listed or read: consent and flag, delete, watermark, month files, salt.</summary>
    private async Task<Ready> PrepareAsync(CancellationToken cancellationToken)
    {
        if (Gate() is { } stopped)
        {
            return new(stopped);
        }

        if (!await FinishDeleteAsync(cancellationToken).ConfigureAwait(false))
        {
            return new(InsightsWriteResult.DeletePending);
        }

        var (readable, watermark) = await ReconcileAsync(cancellationToken).ConfigureAwait(false);
        if (!readable)
        {
            return new(InsightsWriteResult.WatermarkUnreadable);
        }

        var stored = files.Scan();
        if (stored.Any(month => month.State == MonthFileState.Newer))
        {
            return new(InsightsWriteResult.NewerVersion);
        }

        if (stored.Any(month => month.State == MonthFileState.Unreadable))
        {
            return new(InsightsWriteResult.UnreadableMonthFile);
        }

        // Rewriting the delete time can wait on the consent lock, and a withdrawal in that wait must stop the salt.
        if (Gate() is { } closed)
        {
            return new(closed);
        }

        return salt.GetOrCreate() is { } hasher
            ? new(null, watermark, stored, hasher)
            : new(InsightsWriteResult.SaltUnavailable);
    }

    private InsightsWriteResult Write(Ready ready, IReadOnlyList<PromptDraft> drafts)
    {
        var cutoff = Cutoff;
        var kept = drafts.Where(draft => draft.Day >= cutoff && IsAfter(draft.SessionStartedAt, ready.Watermark)).ToList();
        if (kept.Count == 0)
        {
            return InsightsWriteResult.Written;
        }

        if (!files.EnsureFolder())
        {
            return InsightsWriteResult.FolderNotRestricted;
        }

        files.Upsert(ready.Stored!, [.. kept.Select(draft => Record(draft, ready.Hasher!))]);
        return InsightsWriteResult.Written;
    }

    /// <summary>Repeats a delete whose marker is still there. False while it is not finished; an unreadable marker stays.</summary>
    private async Task<bool> FinishDeleteAsync(CancellationToken cancellationToken)
    {
        var state = ReadTime(MarkerPath, out var at);
        if (state != TimeState.Ok)
        {
            return state == TimeState.Missing;
        }

        try
        {
            return await DeleteUpToAsync(at, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("An interrupted delete could not be finished ({ExceptionType})", ex.GetType().Name);
            return false;
        }
    }

    /// <summary>Steps 2 to 4 of a delete. The marker stays when neither watermark copy holds the time.</summary>
    private async Task<bool> DeleteUpToAsync(DateTimeOffset at, CancellationToken cancellationToken)
    {
        var inRecord = await answers.SetClearedAtAsync(ConsentKind, at, cancellationToken).ConfigureAwait(false);
        var inFile = files.EnsureFolder();
        if (inFile && !(ReadTime(ClearedPath, out var stored) == TimeState.Ok && stored > at))
        {
            WriteTime(ClearedPath, at);
        }

        files.DeleteMonthFiles();
        if (!inRecord && !inFile)
        {
            return false;
        }

        fs.File.Delete(MarkerPath);
        return true;
    }

    /// <summary>
    /// The two watermark copies (ADR-0008, amendment of #544): the later time wins and the other copy is rewritten. Not readable
    /// when a copy cannot be read or cannot be rewritten: then nothing is re-added.
    /// </summary>
    private async Task<(bool Readable, DateTimeOffset? Watermark)> ReconcileAsync(CancellationToken cancellationToken)
    {
        var local = ReadTime(ClearedPath, out var inFile);
        var other = answers.ReadClearedAt(ConsentKind);
        if (local == TimeState.Unreadable || other.State == ConsentTimeState.Unreadable)
        {
            logger.LogWarning("Per-prompt records are paused: a copy of the delete time cannot be read");
            return (false, null);
        }

        DateTimeOffset? fileTime = local == TimeState.Ok ? inFile : null;
        var latest = fileTime > other.At || other.At is null ? fileTime : other.At;
        if (latest is not { } watermark)
        {
            return (true, null);
        }

        if (other.At != watermark && !await answers.SetClearedAtAsync(ConsentKind, watermark, cancellationToken).ConfigureAwait(false))
        {
            logger.LogWarning("Per-prompt records are paused: the delete time could not be rewritten");
            return (false, null);
        }

        if (fileTime != watermark)
        {
            if (!files.EnsureFolder())
            {
                logger.LogWarning("Per-prompt records are paused: the delete time could not be rewritten");
                return (false, null);
            }

            WriteTime(ClearedPath, watermark);
        }

        return (true, watermark);
    }

    private void WriteTime(string path, DateTimeOffset at)
    {
        var text = new JsonObject
        {
            ["clearedAt"] = at.UtcDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture),
            ["schemaVersion"] = CurrentSchemaVersion,
        }.ToJsonString();
        InsightsFiles.WriteAtomic(fs, logger, path, text, OwnInsightsFiles.Watermark);
    }

    /// <summary>The time of the marker or of <c>cleared.json</c>. A file that is provably somebody else's counts as missing.</summary>
    private TimeState ReadTime(string path, out DateTimeOffset at) => ReadTime(path, out at, out _);

    private TimeState ReadTime(string path, out DateTimeOffset at, out bool inUse)
    {
        inUse = false;
        at = default;
        if (!fs.File.Exists(path) || InsightsFiles.IsForeign(fs, path, OwnInsightsFiles.Watermark))
        {
            return TimeState.Missing;
        }

        try
        {
            // A repeated property would otherwise throw only at the first access, past the catch below.
            var node = JsonNode.Parse(fs.File.ReadAllText(path), documentOptions: new() { AllowDuplicateProperties = false })!.AsObject();
            return (int?)node["schemaVersion"] == CurrentSchemaVersion
                && DateTimeOffset.TryParse(
                    (string?)node["clearedAt"], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out at)
                    ? TimeState.Ok
                    : TimeState.Unreadable;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException or NullReferenceException)
        {
            inUse = IsInUse(ex);
            return TimeState.Unreadable;
        }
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

    private sealed record Ready(
        InsightsWriteResult? Stopped,
        DateTimeOffset? Watermark = null,
        IReadOnlyList<MonthFileRead<PromptRecord>>? Stored = null,
        ProjectHasher? Hasher = null);
}
