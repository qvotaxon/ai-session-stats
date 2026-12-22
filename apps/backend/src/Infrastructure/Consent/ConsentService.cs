using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Snapshots;

namespace SessionInsights.Infrastructure.Consent;

/// <summary>Give, decline and withdraw per kind, and the start-up invariant (issue #549; ADR-0008 and ADR-0021 amendments).</summary>
internal sealed class ConsentService(
    ConsentStore store,
    ConsentStateReader reader,
    ISnapshotStore snapshots,
    ConsentCatalogue catalogue,
    TimeProvider clock) : IConsentService
{
    public ConsentState StateOf(string consentKind) => reader.StateOf(consentKind);

    public bool PromptAsks(string consentKind) =>
        ConsentRules.PromptAsks(consentKind, reader.StateOf(consentKind), reader.DataHeld());

    public Task<ConsentChangeResult> GiveAsync(string consentKind, CancellationToken cancellationToken) =>
        MutateAsync(
            consentKind,
            steps =>
            {
                if (consentKind == ConsentKinds.AgentNames && reader.StateOf(ConsentKinds.UsageHistory) != ConsentState.Given)
                {
                    return ConsentChangeResult.NamesNeedHistory;
                }

                var record = LoadForWrite();

                // A recorded withdrawal whose deletes did not finish (a failed delete, a crash) is finished before a new give is
                // appended: otherwise the latest answer would be a give, start-up would never repeat step (2), and the old data would
                // live on under the new consent. A failed delete throws, so no give is recorded over leftover data.
                if (consentKind == ConsentKinds.UsageHistory)
                {
                    var changes = record.Answers(ConsentKinds.UsageHistory).Where(a => a.Action != ConsentAction.Decline).ToList();
                    if (changes.Count > 0 && changes[^1].Action == ConsentAction.Withdraw && reader.HasStartupWork())
                    {
                        steps.DeleteHistory();
                        store.DeleteAsideFiles();
                    }

                    // The salt comes first: a crash between the two leaves a salt and no answer, which the next grant treats as a lost
                    // record (no new salt). The other order could leave a given consent without a salt, which pauses writing.
                    var facts = new GrantFacts(changes.Count > 0, changes.Count > 0 && changes[^1].Action == ConsentAction.Withdraw, store.AsideFiles().Count > 0);
                    if (steps.CreateSaltForGrant(facts) == GrantSaltResult.FolderNotRestricted)
                    {
                        return ConsentChangeResult.FolderNotRestricted;
                    }
                }
                else if (record.Answers(ConsentKinds.AgentNames).LastOrDefault(a => a.Action != ConsentAction.Decline) is { Action: ConsentAction.Withdraw } withdrawn)
                {
                    // A names withdrawal that did not finish is finished first. A journal that cannot be read is deleted only when it was
                    // last written before that withdrawal answer: it then belongs to the unfinished withdrawal and may hold names. One
                    // written after it holds metric data of the new period and is kept (it only pauses the store). A failed delete throws,
                    // so no give is recorded over leftover names.
                    var staleJournal = steps.HasUnreadableJournalWrittenBefore(withdrawn.At);
                    if (steps.HasNameData() || staleJournal)
                    {
                        steps.DeleteNames(deleteUnreadableJournal: staleJournal);
                    }
                }

                return Append(record, consentKind, ConsentAction.Give, steps);
            },
            cancellationToken);

    public Task<ConsentChangeResult> DeclineAsync(string consentKind, CancellationToken cancellationToken) =>
        MutateAsync(consentKind, steps => Append(LoadForWrite(), consentKind, ConsentAction.Decline, steps), cancellationToken);

    public Task<ConsentChangeResult> WithdrawAsync(string consentKind, CancellationToken cancellationToken) =>
        MutateAsync(
            consentKind,
            steps =>
            {
                // Step 1 is one durable write; nothing is deleted before it. Step 2 deletes; for usage-history it removes the folder,
                // the marker, the lock and every consent file renamed aside. consents.json itself is kept until uninstall.
                var history = consentKind == ConsentKinds.UsageHistory;
                var outcome = Withdraw(LoadForWrite(), consentKind, history, steps);
                if (outcome == ConsentChangeResult.Done)
                {
                    if (history)
                    {
                        steps.DeleteHistory();
                        store.DeleteAsideFiles();
                    }
                    else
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
        await snapshots.RunExclusiveAsync(steps => result = action(steps), cancellationToken).ConfigureAwait(false);
        return result;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        // A fresh install has nothing to read or act on: no lock file and no folder are created.
        if (!store.Exists && !reader.HasStartupWork())
        {
            return;
        }

        await snapshots.RunExclusiveAsync(
            steps =>
            {
                // The lock comes first. (1) read the consent state, and rename an unreadable file aside; (2) finish a recorded
                // withdrawal; (3) finish a pending Clear, in every other state; (4) and (5) recovery, only while usage-history is
                // given. Nothing else is deleted.
                var latest = LoadForWrite().Answers(ConsentKinds.UsageHistory).LastOrDefault(a => a.Action != ConsentAction.Decline);
                if (latest?.Action == ConsentAction.Withdraw)
                {
                    steps.DeleteHistory();
                    store.DeleteAsideFiles();
                }
                else
                {
                    FinishPendingClear(steps);
                    if (reader.StateOf(ConsentKinds.UsageHistory) == ConsentState.Given)
                    {
                        steps.Recover();
                    }
                }
            },
            cancellationToken).ConfigureAwait(false);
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

    /// <summary>The record, with an unreadable file renamed aside first so that a new answer starts a new record.</summary>
    private ConsentRecord LoadForWrite()
    {
        var record = store.Load();
        if (record.Health != ConsentFileHealth.Unreadable)
        {
            return record;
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

    private ConsentChangeResult Append(ConsentRecord record, string kind, ConsentAction action, IExclusiveSteps steps)
    {
        record.Append(kind, new ConsentAnswer(action, catalogue.CurrentVersion(kind), clock.GetUtcNow()));
        return Write(record, steps);
    }

    private ConsentChangeResult Withdraw(ConsentRecord record, string kind, bool history, IExclusiveSteps steps)
    {
        var now = clock.GetUtcNow();
        if (record.Answers(kind).LastOrDefault()?.Action != ConsentAction.Withdraw)
        {
            record.Append(kind, new ConsentAnswer(ConsentAction.Withdraw, catalogue.CurrentVersion(kind), now));
        }

        if (history)
        {
            if (record.Answers(ConsentKinds.AgentNames).LastOrDefault()?.Action == ConsentAction.Give)
            {
                record.Append(ConsentKinds.AgentNames, new ConsentAnswer(ConsentAction.Withdraw, catalogue.CurrentVersion(ConsentKinds.AgentNames), now));
            }

            record.RemoveClearedAt();
        }

        return Write(record, steps);
    }
}
