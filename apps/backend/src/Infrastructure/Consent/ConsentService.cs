using System.IO;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.UsageHistory;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Infrastructure.Snapshots;

namespace SessionInsights.Infrastructure.Consent;

/// <summary>Give, decline and withdraw per kind, and the start-up invariant (issue #549, #608; ADR-0008 and ADR-0021 amendments).</summary>
internal sealed class ConsentService(
    ConsentStore store,
    ConsentStateReader reader,
    ISnapshotStore snapshots,
    ConsentCatalogue catalogue,
    TimeProvider clock,
    IOwnSessionsFolders? folders = null,
    FolderConfirmationKey? confirmationKey = null,
    ILogger<ConsentService>? logger = null,
    InsightsConsent? insights = null,
    ConsentStartupState? startup = null) : IConsentService
{
    internal ConsentCatalogue Catalogue => catalogue;

    public ConsentState StateOf(string consentKind) => reader.StateOf(consentKind);

    // A record that cannot be opened or is newer holds an answer that counts again later, so nothing is asked (#924).
    public bool PromptAsks(string consentKind) =>
        RecordProblem() is not (ConsentRecordProblem.CannotOpen or ConsentRecordProblem.Newer)
        && DataHeld() is { } held
        && ConsentRules.PromptAsks(consentKind, reader.StateOf(consentKind), held);

    public ConsentRecordProblem RecordProblem() => store.Load().Problem;

    /// <summary>Whether data is stored; null when that cannot be listed after a recorded withdrawal, and then nothing is asked (#924).</summary>
    private bool? DataHeld()
    {
        try
        {
            return reader.DataHeld();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && WithdrawalRecorded())
        {
            return null;
        }
    }

    private bool WithdrawalRecorded()
    {
        var record = store.Load();
        return record.Health == ConsentFileHealth.Ok && ClearAnswer.WithdrawalRecorded(record.Answers(ConsentKinds.UsageHistory));
    }

    /// <summary>
    /// A listing of the stored data. After a recorded withdrawal, one that fails counts as held, so that the card can say that it
    /// cannot check; in every other case the read fails, so that no text form is guessed (#924).
    /// </summary>
    private bool ListedAsHeld(Func<bool> list)
    {
        try
        {
            return list();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && WithdrawalRecorded())
        {
            return true;
        }
    }

    public void StopStoring(string consentKind) => reader.Stop.Set(consentKind);

    public bool IsStopped(string consentKind) => reader.Stop.IsStopped(consentKind);

    public bool StartupPending => startup is { Finished: false };

    public async Task<ConsentTextForm> FormForAsync(string consentKind, CancellationToken cancellationToken)
    {
        // Without the folder there is nothing stored, and taking the lock would create the data root on a fresh install.
        if (!ListedAsHeld(reader.HasSnapshotsFolder))
        {
            return ConsentTextForm.Normal;
        }

        var held = false;
        try
        {
            await snapshots.RunExclusiveAsync(_ => held = ListedAsHeld(() => reader.HoldsRows(consentKind)), cancellationToken).ConfigureAwait(false);
        }
        catch (UnauthorizedAccessException) when (WithdrawalRecorded())
        {
            // The data root itself cannot be listed. A lock that is not free is an IOException and still fails the read.
            return ConsentTextForm.StoredData;
        }

        return held ? ConsentTextForm.StoredData : ConsentTextForm.Normal;
    }

    public Task<ConsentChangeResult> GiveAsync(string consentKind, ConsentShown shown, CancellationToken cancellationToken)
    {
        Validate(consentKind, shown);

        // This give ends only a stop that is set by now, not one of a withdrawal that comes while it runs (#924).
        var stopMark = reader.Stop.Mark;

        // The own-sessions check runs before the lock and before anything is written, so a refused give leaves no trace (issue #657).
        // Only a usage-history give is checked; the reading is taken once, and the hashes are made from it.
        if (consentKind == ConsentKinds.UsageHistory && catalogue.Knows(consentKind) && folders is not null)
        {
            var reading = folders.ReadSources();
            if (reading.Flags.NeedsOwnSessionsConfirmation)
            {
                if (!reading.Confirmable || reading.Raised.Count == 0)
                {
                    return Task.FromResult(ConsentChangeResult.FolderNotConfirmable);
                }

                return Covers(shown.Confirmation, reading)
                    ? GiveCoreAsync(consentKind, shown, reading, stopMark, cancellationToken)
                    : Task.FromResult(ConsentChangeResult.FolderConfirmationRequired);
            }
        }

        return NotifyWhenDoneAsync(consentKind, ConsentAction.Give, GiveCoreAsync(consentKind, shown, null, stopMark, cancellationToken));
    }

    /// <summary>The notification of issue #620, after <see cref="MutateAsync"/> has returned and so released the lock.</summary>
    private async Task<ConsentChangeResult> NotifyWhenDoneAsync(string consentKind, ConsentAction action, Task<ConsentChangeResult> change)
    {
        var result = await change.ConfigureAwait(false);
        if (result == ConsentChangeResult.Done)
        {
            insights?.Publish(consentKind, action);
        }

        return result;
    }

    /// <summary>True when the confirmation names every (source, kind) that the reading raised.</summary>
    private static bool Covers(OwnSessionsConfirmation? confirmation, SourceFolderReading reading) =>
        confirmation is not null
        && reading.Raised.All(raised => confirmation.Kinds.Any(kind => kind.Kind == raised.Kind && SourceOf(kind.Source) == raised.Source));

    private static OwnFolderSource SourceOf(OwnSessionsSource source) =>
        source == OwnSessionsSource.Claude ? OwnFolderSource.Claude : OwnFolderSource.Copilot;

    public Task<ConsentChangeResult> DeclineAsync(string consentKind, ConsentShown shown, CancellationToken cancellationToken)
    {
        Validate(consentKind, shown);
        return MutateAsync(consentKind, steps => Append(LoadForWrite(), consentKind, ConsentAction.Decline, shown, steps), cancellationToken);
    }

    private Task<ConsentChangeResult> GiveCoreAsync(string consentKind, ConsentShown shown, SourceFolderReading? raised, long stopMark, CancellationToken cancellationToken) =>
        MutateAsync(
            consentKind,
            steps =>
            {
                if (consentKind == ConsentKinds.AgentNames
                    && (reader.StateOf(ConsentKinds.UsageHistory) != ConsentState.Given || IsStopped(ConsentKinds.UsageHistory)))
                {
                    return ConsentChangeResult.NamesNeedHistory;
                }

                var record = LoadForWrite();
                FolderConfirmation? confirmation = null;

                // A recorded withdrawal whose deletes did not finish (a failed delete, a crash) is finished before a new give is
                // appended: otherwise the latest answer would be a give, start-up would never repeat step (2), and the old data would
                // live on under the new consent. A failed delete throws, so no give is recorded over leftover data.
                if (consentKind == ConsentKinds.UsageHistory)
                {
                    var changes = record.Answers(ConsentKinds.UsageHistory).Where(a => a.Action != ConsentAction.Decline).ToList();
                    if (changes.Count > 0 && changes[^1].Action == ConsentAction.Withdraw)
                    {
                        if (reader.HasStartupWork())
                        {
                            steps.DeleteHistory();
                            store.DeleteAsideFiles();
                        }

                        // Also without start-up work: a key that could not be deleted may be all that is left, and Ensure would reuse it.
                        DeleteFolderCodes(record);
                    }

                    // The key comes before the salt, and no MarkWritten follows it: the key file keeps the lock and the data root through
                    // the entry comparison of RunExclusiveAsync, and holds no personal data. Clear keeps it.
                    if (raised is not null)
                    {
                        var key = confirmationKey?.Ensure();
                        if (key is null)
                        {
                            return ConsentChangeResult.FileNotRestricted;
                        }

                        confirmation = new FolderConfirmation(
                        [
                            .. raised.Raised.Select(folder =>
                            {
                                var source = OwnFolderLabels.Source(folder.Source);
                                return new ConfirmedFolder(source, OwnFolderLabels.Kind(folder.Kind), FolderConfirmationHash.Compute(key, source, folder.FinalPath!));
                            }),
                        ]);
                    }

                    // The salt comes first: a crash between the two leaves a salt and no answer, which the next grant treats as a lost
                    // record (no new salt). The other order could leave a given consent without a salt, which pauses writing.
                    var facts = new GrantFacts(changes.Count > 0, changes.Count > 0 && changes[^1].Action == ConsentAction.Withdraw, store.AsideFiles().Count > 0);
                    if (steps.CreateSaltForGrant(facts) == GrantSaltResult.FolderNotRestricted)
                    {
                        return ConsentChangeResult.FolderNotRestricted;
                    }
                }
                else if (consentKind == ConsentKinds.AgentNames)
                {
                    // A failed delete throws, so no give is recorded over leftover names.
                    FinishNamesWithdrawal(record, steps);
                }

                var appended = Append(record, consentKind, ConsentAction.Give, shown, steps, confirmation);
                if (appended == ConsentChangeResult.Done)
                {
                    reader.Stop.Given(consentKind, stopMark);
                }

                return appended;
            },
            cancellationToken);

    /// <summary>The folder codes of the record (in memory, for the caller to write) and the key that makes them (issue #728). A failed delete throws.</summary>
    private void DeleteFolderCodes(ConsentRecord record)
    {
        record.EmptyConfirmedFolders();
        confirmationKey?.Delete();
    }

    /// <summary>
    /// Finishes a recorded withdrawal of agent-names whose deletes did not finish (the latest answer that is not a decline is the
    /// withdraw). A journal that cannot be read is deleted only when it was last written at or before that withdrawal answer: it then
    /// belongs to the unfinished withdrawal and may hold names. One written after it holds metric data of the new period and is kept (it
    /// only pauses the store). Nothing is deleted when no names are held. A failed delete throws.
    /// </summary>
    private static void FinishNamesWithdrawal(ConsentRecord record, IExclusiveSteps steps)
    {
        if (record.Answers(ConsentKinds.AgentNames).LastOrDefault(a => a.Action != ConsentAction.Decline) is not { Action: ConsentAction.Withdraw } withdrawn)
        {
            return;
        }

        var staleJournal = steps.HasUnreadableJournalWrittenBefore(withdrawn.At);
        if (steps.HasNameData() || staleJournal)
        {
            steps.DeleteNames(deleteUnreadableJournal: staleJournal);
        }
    }

    public Task<ConsentChangeResult> WithdrawAsync(string consentKind, ConsentSurface surface, CancellationToken cancellationToken)
    {
        ValidateSurface(surface);
        return NotifyWhenDoneAsync(consentKind, ConsentAction.Withdraw, WithdrawStoppingAsync(consentKind, surface, cancellationToken));
    }

    /// <summary>
    /// Stops storing before the save is tried, and again when the save did not happen, whatever the reason: a give that held the lock
    /// meanwhile may have ended the first stop (#924).
    /// </summary>
    private async Task<ConsentChangeResult> WithdrawStoppingAsync(string consentKind, ConsentSurface surface, CancellationToken cancellationToken)
    {
        var saved = false;
        StopStoring(consentKind);
        try
        {
            return await WithdrawCoreAsync(consentKind, surface, () => saved = true, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (!saved)
            {
                StopStoring(consentKind);
            }
        }
    }

    private Task<ConsentChangeResult> WithdrawCoreAsync(
        string consentKind, ConsentSurface surface, Action onSaved, CancellationToken cancellationToken) =>
        MutateAsync(
            consentKind,
            steps =>
            {
                // Step 1 is one durable write; nothing is deleted before it. Step 2 deletes; for usage-history it removes the folder,
                // the marker, the lock and every consent file renamed aside, and last the folder-confirmation key; the folder codes leave
                // consents.json in the write of step 1. consents.json itself is kept until uninstall.
                var history = consentKind == ConsentKinds.UsageHistory;
                var outcome = Withdraw(LoadForWrite(), consentKind, history, surface, steps);
                if (outcome == ConsentChangeResult.Done)
                {
                    onSaved();
                    reader.Stop.Withdrawn(consentKind);
                    if (history)
                    {
                        steps.DeleteHistory();
                        store.DeleteAsideFiles();
                        confirmationKey?.Delete();
                    }
                    else if (consentKind == ConsentKinds.AgentNames)
                    {
                        steps.DeleteNames(deleteUnreadableJournal: true);
                    }
                }

                return outcome;
            },
            cancellationToken);

    /// <summary>
    /// Every read-modify-write of <c>consents.json</c> runs under the store lock, so that no answer is lost to a concurrent one. The
    /// salt step and the deletes run as steps of the same hold, because the store's own methods would take the lock again.
    /// </summary>
    private async Task<ConsentChangeResult> MutateAsync(string consentKind, Func<IExclusiveSteps, ConsentChangeResult> action, CancellationToken cancellationToken)
    {
        if (!catalogue.Knows(consentKind))
        {
            return ConsentChangeResult.UnknownKind;
        }

        var result = ConsentChangeResult.Done;
        await snapshots.RunExclusiveAsync(
            steps =>
            {
                // Nothing is answered over a record that cannot be opened or is newer: nothing is renamed or saved (#924).
                if (RecordProblem() is ConsentRecordProblem.CannotOpen or ConsentRecordProblem.Newer)
                {
                    throw new ConsentRecordUnavailableException();
                }

                result = action(steps);
            },
            cancellationToken).ConfigureAwait(false);
        return result;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        // A fresh install has nothing to read or act on: no lock file and no folder are created.
        if (store.Load().Health == ConsentFileHealth.Missing && !reader.HasStartupWork())
        {
            return;
        }

        var unavailable = false;
        await snapshots.RunExclusiveAsync(
            steps =>
            {
                // A record that cannot be used says nothing about a withdrawal. A pending Clear is the user's own choice and is
                // finished; the rest of start-up waits.
                if (RecordProblem() is ConsentRecordProblem.CannotOpen or ConsentRecordProblem.Newer)
                {
                    FinishPendingClear(steps);
                    unavailable = true;
                    return;
                }

                // The lock comes first. (1) read the consent state, and rename an unreadable file aside; (2) finish a recorded
                // withdrawal of usage-history; (3) finish a pending Clear, in every other state; (3b) finish a recorded withdrawal of
                // agent-names, in the same states; (4) and (5) recovery, only while usage-history is given. Nothing else is deleted.
                var record = LoadForWrite();
                var latest = record.Answers(ConsentKinds.UsageHistory).LastOrDefault(a => a.Action != ConsentAction.Decline);
                if (latest?.Action == ConsentAction.Withdraw)
                {
                    steps.DeleteHistory();
                    store.DeleteAsideFiles();

                    // A write that could not restrict the file changes nothing; the codes are useless without the key, which goes anyway.
                    if (record.EmptyConfirmedFolders())
                    {
                        _ = Write(record, steps);
                    }

                    confirmationKey?.Delete();
                }
                else
                {
                    FinishPendingClear(steps);
                    FinishNamesWithdrawalAtStartup(record, steps);
                    if (reader.StateOf(ConsentKinds.UsageHistory) == ConsentState.Given)
                    {
                        steps.Recover();
                    }
                }
            },
            cancellationToken).ConfigureAwait(false);
        if (unavailable)
        {
            throw new ConsentRecordUnavailableException();
        }
    }

    /// <summary>
    /// Start-up step (3b). A names delete that fails is logged by exception type only and start-up goes on: no name is written or
    /// rolled forward while agent-names is not given, and the next start tries again.
    /// </summary>
    private void FinishNamesWithdrawalAtStartup(ConsentRecord record, IExclusiveSteps steps)
    {
        try
        {
            FinishNamesWithdrawal(record, steps);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            logger?.LogWarning("An unfinished withdrawal of agent-names could not be finished at start-up ({ExceptionType}); the next start tries again", ex.GetType().Name);
        }
    }

    /// <summary>Start-up step (3): a Clear whose marker is still there repeats steps (2) to (5) with the marker's time, in every consent state.</summary>
    private void FinishPendingClear(IExclusiveSteps steps)
    {
        var marker = steps.ReadClearMarker();
        if (marker.State == ClearMarkerState.Missing)
        {
            return;
        }

        // A marker that cannot be read is finished with the start time: usage written since that Clear is lost rather than kept (owner decision of 2026-12-22).
        var at = marker.State == ClearMarkerState.Ok ? marker.At!.Value : ClearInstant.CeilToMillisecond(clock.GetUtcNow());

        // A Clear that could keep no copy of its time reports it and leaves the marker; start-up goes on, and the next start repeats the Clear.
        ClearProcedure.Marked(steps, store, at);
    }

    /// <summary>The record, with a damaged file renamed aside first so that a new answer starts a new record.</summary>
    private ConsentRecord LoadForWrite()
    {
        var record = store.Load();
        if (record.Health != ConsentFileHealth.Unreadable)
        {
            return record;
        }

        // Only content that was read and cannot be parsed is damaged; anything else is left as it is (#924).
        if (record.Problem != ConsentRecordProblem.Damaged)
        {
            throw new ConsentRecordUnavailableException();
        }

        store.RenameAside(clock.GetUtcNow());
        return store.Load();
    }

    private ConsentChangeResult Write(ConsentRecord record, IExclusiveSteps steps)
    {
        if (!store.Write(record))
        {
            return ConsentChangeResult.FileNotRestricted;
        }

        steps.MarkWritten();
        return ConsentChangeResult.Done;
    }

    /// <summary>
    /// A text the catalogue does not know is refused before the lock and before anything is written: a screen that shows an older
    /// version, or a revision that does not exist, would otherwise record consent to a text the user did not see. An unknown kind is not
    /// checked here; it gets <see cref="ConsentChangeResult.UnknownKind"/>.
    /// </summary>
    private void Validate(string consentKind, ConsentShown shown)
    {
        if (!Enum.IsDefined(shown.Variant) || !Enum.IsDefined(shown.Form))
        {
            throw new ArgumentOutOfRangeException(nameof(shown), "The shown text variant or form is not a defined value.");
        }

        ValidateSurface(shown.Surface);
        ValidateText(consentKind, shown);
        ValidateConfirmation(shown.Confirmation);
    }

    /// <summary>A confirmed kind must name a defined source and a result that raises the flag; anything else is a caller defect, refused before the lock.</summary>
    private static void ValidateConfirmation(OwnSessionsConfirmation? confirmation)
    {
        if (confirmation is not null
            && confirmation.Kinds.Any(kind => !Enum.IsDefined(kind.Source) || !Enum.IsDefined(kind.Kind) || !OwnFolderRules.RaisesFlag(kind.Kind)))
        {
            throw new ArgumentOutOfRangeException(nameof(confirmation), "The confirmed folder kind is not a defined kind that raises the flag.");
        }
    }

    private static void ValidateSurface(ConsentSurface surface)
    {
        if (!Enum.IsDefined(surface))
        {
            throw new ArgumentOutOfRangeException(nameof(surface), "The surface is not a defined value.");
        }
    }

    private void ValidateText(string consentKind, ConsentShown shown)
    {
        if (!catalogue.Knows(consentKind))
        {
            return;
        }

        if (shown.Version != catalogue.CurrentVersion(consentKind))
        {
            throw new ArgumentOutOfRangeException(nameof(shown), "The shown text version is not the current version of this consent kind.");
        }

        if (shown.Revision < 1 || shown.Revision > catalogue.LatestRevision(consentKind, shown.Version))
        {
            throw new ArgumentOutOfRangeException(nameof(shown), "The shown text revision does not exist.");
        }
    }

    private ConsentChangeResult Append(ConsentRecord record, string kind, ConsentAction action, ConsentShown shown, IExclusiveSteps steps, FolderConfirmation? confirmation = null)
    {
        record.Append(
            kind,
            new ConsentAnswer(
                action,
                shown.Version,
                clock.GetUtcNow(),
                shown.Revision,
                ConsentLabels.Of(shown.Variant),
                ConsentLabels.Of(shown.Surface),
                ConsentLabels.Of(shown.Form),
                confirmation));
        return Write(record, steps);
    }

    /// <summary>A withdrawal shows no text: it records the current version and revision, and the screen it was made on.</summary>
    private ConsentAnswer WithdrawAnswer(string kind, ConsentSurface surface, DateTimeOffset at) =>
        new(ConsentAction.Withdraw, catalogue.CurrentVersion(kind), at, catalogue.CurrentRevision(kind), Surface: ConsentLabels.Of(surface));

    private ConsentChangeResult Withdraw(ConsentRecord record, string kind, bool history, ConsentSurface surface, IExclusiveSteps steps)
    {
        var now = clock.GetUtcNow();
        if (record.Answers(kind).LastOrDefault()?.Action != ConsentAction.Withdraw)
        {
            record.Append(kind, WithdrawAnswer(kind, surface, now));
        }

        if (history)
        {
            if (record.Answers(ConsentKinds.AgentNames).LastOrDefault()?.Action == ConsentAction.Give)
            {
                record.Append(ConsentKinds.AgentNames, WithdrawAnswer(ConsentKinds.AgentNames, surface, now));
            }

            record.RemoveClearedAt();
            record.EmptyConfirmedFolders();
        }

        return Write(record, steps);
    }
}
