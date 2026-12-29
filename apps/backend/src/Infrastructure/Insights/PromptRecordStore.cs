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

    private string ClearedPath =>fs.Path.Combine(files.Folder, OwnInsightsFiles.ClearedFileName);

    /// <summary>
    /// Why nothing may be read from a transcript or written now because of the consent or the folder flag, or null. Without consent
    /// no file is touched.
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

        return folders.ReadSources().Flags.NeedsOwnSessionsConfirmation && !confirmation.IsConfirmed(ConsentKind)
            ? InsightsWriteResult.FolderNotConfirmed
            : null;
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
    /// At start: an interrupted delete is repeated, whatever the consent state. While the kind is given, the watermark copies are
    /// then made equal, the temp files of a crashed salt creation go and the salt is created when it may be. Only start cleans those
    /// temp files, because another kind creates the salt under its own lock.
    /// </summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!startup.Finished || (!consent.IsGiven(ConsentKind) && !fs.File.Exists(MarkerPath)))
        {
            return;
        }

        await files.LockedAsync(
            async () =>
            {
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

    /// <summary>At a grant of this kind: the same without the temp files. It reads no transcript, so a folder flag does not stop it.</summary>
    public async Task GrantAsync(CancellationToken cancellationToken)
    {
        if (!startup.Finished || !consent.IsGiven(ConsentKind))
        {
            return;
        }

        await files.LockedAsync(
            async () =>
            {
                if (consent.IsGiven(ConsentKind) && await FinishDeleteAsync(cancellationToken).ConfigureAwait(false))
                {
                    await ReconcileAsync(cancellationToken).ConfigureAwait(false);
                    if (consent.IsGiven(ConsentKind))
                    {
                        salt.GetOrCreate();
                    }
                }

                return true;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The user's action "start a new salt", only while the kind is given. False when nothing was done.</summary>
    public async Task<bool> StartNewSaltAsync(CancellationToken cancellationToken)
    {
        if (!startup.Finished || !consent.IsGiven(ConsentKind))
        {
            return false;
        }

        return await files.LockedAsync(() => consent.IsGiven(ConsentKind) && salt.StartNew() is not null, cancellationToken)
            .ConfigureAwait(false);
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

    /// <summary>
    /// The per-kind delete without withdrawing the consent (#626, Scope 5): marker, both watermark copies, month and temp files,
    /// marker. What is left undone keeps the marker, and the call throws; the next start or write repeats it. Without consent and
    /// without a folder there is nothing to delete and nothing is created.
    /// </summary>
    public async Task DeleteAsync(CancellationToken cancellationToken)
    {
        if (!consent.IsGiven(ConsentKind) && !files.FolderExists && !fs.File.Exists(MarkerPath))
        {
            return;
        }

        var done = await files.LockedAsync(
            async () =>
            {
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
            throw new IOException("The delete is not complete: its time could not be stored.");
        }
    }

    /// <summary>The withdrawal of the kind is built in #627. It has other watermark rules than <see cref="DeleteAsync"/>.</summary>
    public Task WithdrawDeleteAsync(CancellationToken cancellationToken) =>
        throw new NotSupportedException("The withdrawal of prompt-records is not built yet (#627).");

    public async Task<InsightsRead<PromptRecord>> ReadAsync(string source, InsightsDayRange days, CancellationToken cancellationToken)
    {
        var all = await ExportAsync(cancellationToken).ConfigureAwait(false);
        return InsightsRead<PromptRecord>.Of(
            [.. all.Rows.Where(r => r.Source == source && r.Day >= days.From && r.Day <= days.To)]);
    }

    /// <summary>Every row that can be read, once each. It runs in every pause.</summary>
    public async Task<InsightsRead<PromptRecord>> ExportAsync(CancellationToken cancellationToken)
    {
        if (!files.FolderExists)
        {
            return InsightsRead<PromptRecord>.Of([]);
        }

        return await files.LockedAsync(() => InsightsRead<PromptRecord>.Of(Rows(files.Scan())), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The user's export as one JSON document (#626, Scope 9): the stored fields, the user's own answers for this kind and, as text,
    /// the month files that could not be read as rows. No summary, and never the salt.
    /// </summary>
    public async Task<JsonObject> BuildExportAsync(CancellationToken cancellationToken)
    {
        if (!files.FolderExists)
        {
            return Export([]);
        }

        return await files.LockedAsync(() => Export(files.Scan()), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The time in <c>prompts.withdraw-done</c>, or null when there is no readable record: missing, damaged, in use or provably
    /// somebody else's. Other fields are ignored, so that a record of a newer version still counts.
    /// </summary>
    internal DateTimeOffset? ReadWithdrawDone()
    {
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
            return null;
        }
    }

    /// <summary>Writes the time of a completed withdrawal, and nothing else.</summary>
    internal void WriteWithdrawDone(DateTimeOffset withdrawnAt)
    {
        var text = new JsonObject { ["withdrawnAt"] = KindWithdrawal.Text(withdrawnAt) }.ToJsonString();
        InsightsFiles.WriteAtomic(fs, logger, WithdrawDonePath, text, OwnInsightsFiles.WithdrawDone);
    }

    private static string Key(PromptRecord row) =>string.Join('\u001f', row.Source, row.SessionId, row.PromptId);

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
    private TimeState ReadTime(string path, out DateTimeOffset at)
    {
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
