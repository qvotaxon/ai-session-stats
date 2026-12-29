using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Infrastructure.Insights;

/// <summary>
/// Calls the store of the per-prompt records at start, at a give and at a withdrawal: an unfinished withdrawal or delete is
/// repeated, a withdrawal deletes without a restart, old rows are purged and the salt is created or removed when it may be. It reads
/// no transcript: back-fill needs the readers of #254. A failure is logged by type and never stops the app.
/// </summary>
internal sealed class InsightsStartup(PromptRecordStore prompts, IInsightsConsent consent, ILogger<InsightsStartup> logger) : IHostedService
{
    private readonly object queue = new();

    /// <summary>All queued work of the answers so far. It never faults.</summary>
    public Task Pending { get; private set; } = Task.CompletedTask;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        consent.Changed += OnChanged;

        // Apart, so that a withdrawal that cannot be completed never stops retention.
        await RunAsync(() => prompts.StartAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
        await RunAsync(() => prompts.PurgeAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        consent.Changed -= OnChanged;
        return Pending;
    }

    /// <summary>A handler returns at once and queues its work: the caller may hold a lock of the store.</summary>
    private void OnChanged(ConsentChange change)
    {
        if (change.ConsentKind != InsightsConsentKinds.PromptRecords)
        {
            return;
        }

        // Both decide from the stored answers, so the order of two answers does not matter.
        Func<Task> work = change.Action == ConsentAction.Withdraw
            ? () => prompts.WithdrawDeleteAsync(CancellationToken.None)
            : () => prompts.GrantAsync(CancellationToken.None);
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
            logger.LogWarning("The insights store could not finish its start or consent work ({ExceptionType})", ex.GetType().Name);
        }
    }
}
