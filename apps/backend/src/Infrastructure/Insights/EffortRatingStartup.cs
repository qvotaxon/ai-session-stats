using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Infrastructure.Insights;

/// <summary>
/// Calls the store of the effort ratings at start, at a give and at a withdrawal: an unfinished withdrawal or delete is repeated,
/// a withdrawal deletes without a restart and old ratings are purged. A failure is logged by type and never stops the app. It is
/// registered before <see cref="InsightsDatabaseStartup"/>, so that the purge set is taken before a copy gets its notice at this
/// start: such a copy survives the start-up purge.
/// </summary>
internal sealed class EffortRatingStartup(
    EffortRatingStore ratings, InsightsDatabase database, IInsightsConsent consent, ILogger<EffortRatingStartup> logger)
    : IHostedService
{
    private readonly object queue = new();

    /// <summary>All queued work of the answers so far. It never faults.</summary>
    public Task Pending { get; private set; } = Task.CompletedTask;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        consent.Changed += OnChanged;
        var noticed = database.NoticedCopies();

        // Apart, so that a delete that cannot be completed never stops retention.
        await RunAsync(() => ratings.StartAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
        await RunAsync(() => ratings.PurgeAsync(noticed, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        consent.Changed -= OnChanged;
        return Pending;
    }

    /// <summary>A handler returns at once and queues its work: the caller may hold a lock of the store.</summary>
    private void OnChanged(ConsentChange change)
    {
        if (change.ConsentKind != InsightsConsentKinds.EffortRatings)
        {
            return;
        }

        // Both decide from the stored answers, so the order of two answers does not matter.
        Func<Task> work = change.Action == ConsentAction.Withdraw
            ? () => ratings.WithdrawDeleteAsync(CancellationToken.None)
            : () => ratings.GrantAsync(CancellationToken.None);
        lock (queue)
        {
            var previous = Pending;
            Pending = Task.Run(async () =>
            {
                await previous.ConfigureAwait(false);
                await RunAsync(work, CancellationToken.None).ConfigureAwait(false);
            });
        }
    }

    /// <summary>The boundary of this background work: any failure is logged and the next work runs.</summary>
    private async Task RunAsync(Func<Task> work, CancellationToken cancellationToken)
    {
        try
        {
            await work().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // The exception type only: its message can name a path.
            logger.LogWarning("The effort ratings could not finish their start or consent work ({ExceptionType})", ex.GetType().Name);
        }
    }
}
