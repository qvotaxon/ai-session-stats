using System;
using System.Linq;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Infrastructure.Consent;

/// <summary>
/// The steps of a Clear (ADR-0008, "The Clear"), run by the caller while it holds the store lock. The consent record is read with
/// <see cref="ConsentStore.Load"/>, never renamed aside: a Clear creates no consent record and moves none (owner decision of 2026-12-22).
/// </summary>
internal static class ClearProcedure
{
    public static ClearResult Run(
        IExclusiveSteps steps, ConsentStore store, ConsentStateReader reader, DateTimeOffset at, FolderConfirmationKey? confirmationKey = null)
    {
        var record = store.Load();
        var latest = record.Answers(ConsentKinds.UsageHistory).LastOrDefault(a => a.Action != ConsentAction.Decline);

        // (a) A recorded withdrawal whose deletes did not finish is finished instead of cleared: writing a watermark after it would
        // survive into the next grant, which must start with none (ADR-0008, #544).
        if (latest?.Action == ConsentAction.Withdraw)
        {
            var work = reader.HasStartupWork();
            if (!work && confirmationKey?.Exists != true)
            {
                return ClearResult.NothingToClear;
            }

            if (work)
            {
                steps.DeleteHistory();
                store.DeleteAsideFiles();
            }

            // The key for confirmed folders may be all that is left of the withdrawal (#924).
            confirmationKey?.Delete();
            return ClearResult.Done;
        }

        // (b) With no snapshots folder and no marker, a Clear writes nothing unless the history was given: then the watermark must still
        // be kept in the consent record, so that a later back-fill never brings the cleared transcripts back.
        var hasFolder = steps.HasSnapshotsFolder();
        if (!hasFolder && steps.ReadClearMarker().State == ClearMarkerState.Missing && latest?.Action != ConsentAction.Give)
        {
            return ClearResult.NothingToClear;
        }

        // (1) The marker, durable before anything else changes. A failure here deletes nothing.
        steps.WriteClearMarker(at);
        return Marked(steps, store, at);
    }

    /// <summary>Steps (2) to (5) for a marker that is durable, with the marker's time (also what start-up repeats).</summary>
    public static ClearResult Marked(IExclusiveSteps steps, ConsentStore store, DateTimeOffset at)
    {
        var result = ClearResult.Done;

        // (2) clearedAt in consents.json; a missing or unreadable record is left as it is: cleared.json holds the watermark alone.
        var recordCopyWritten = false;
        var record = store.Load();
        if (record.Health == ConsentFileHealth.Ok)
        {
            record.SetClearedAt(at);
            if (!store.Write(record))
            {
                result = ClearResult.DoneWithoutAccessRule;
            }
            else
            {
                recordCopyWritten = true;
                steps.MarkWritten();
            }
        }

        // (3) and (4): cleared.json, then the deletes. ClearData creates the folder, so it is skipped when there is none.
        var dataCleared = false;
        if (steps.HasSnapshotsFolder())
        {
            dataCleared = true;
            if (steps.ClearData(at) == SnapshotStoreResult.ClearedWithoutAccessRule)
            {
                result = ClearResult.DoneWithoutAccessRule;
            }
        }

        // No copy of the watermark is durable: the Clear is not finished. The marker stays, so that a retry or the next start repeats it.
        if (!recordCopyWritten && !dataCleared)
        {
            return ClearResult.Failed;
        }

        // (5)
        steps.DeleteClearMarker();
        return result;
    }
}
