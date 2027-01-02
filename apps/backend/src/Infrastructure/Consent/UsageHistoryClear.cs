using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Snapshots;

namespace SessionInsights.Infrastructure.Consent;

/// <summary>The user's Clear (issue #552): the whole of it runs as one body of the store's exclusive hold, so the instant is taken inside the lock.</summary>
internal sealed class UsageHistoryClear(
    ConsentStore store, ConsentStateReader reader, ISnapshotStore snapshots, TimeProvider clock, FolderConfirmationKey? confirmationKey = null)
    : IUsageHistoryClear
{
    public async Task<ClearResult> ClearAsync(CancellationToken cancellationToken)
    {
        var result = ClearResult.Failed;
        try
        {
            await snapshots.RunExclusiveAsync(
                steps =>
                {
                    // Rounded up, so that no batch built before this instant can be at or after the watermark.
                    var at = ClearInstant.CeilToMillisecond(clock.GetUtcNow());
                    result = ClearProcedure.Run(steps, store, reader, at, confirmationKey);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Before the marker is durable nothing was deleted; after it, the marker stays and a retry or the next start finishes the Clear.
            return ClearResult.Failed;
        }

        return result;
    }
}
