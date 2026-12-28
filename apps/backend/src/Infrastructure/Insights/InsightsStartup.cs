using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Infrastructure.Insights;

/// <summary>
/// Calls the store of the per-prompt records at start and at a grant: an interrupted delete is repeated and the salt is created
/// when it may be. It reads no transcript: back-fill needs the readers of #254. A failure is logged by type and never stops the app.
/// </summary>
internal sealed class InsightsStartup(PromptRecordStore prompts, IInsightsConsent consent, ILogger<InsightsStartup> logger) : IHostedService
{
    /// <summary>The work of the latest grant.</summary>
    public Task Pending { get; private set; } = Task.CompletedTask;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        consent.Changed += OnChanged;
        await RunAsync(() => prompts.StartAsync(cancellationToken)).ConfigureAwait(false);
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        consent.Changed -= OnChanged;
        return Pending;
    }

    /// <summary>A handler returns at once and queues its work: the caller may hold a lock of the store.</summary>
    private void OnChanged(ConsentChange change)
    {
        if (change is { ConsentKind: InsightsConsentKinds.PromptRecords, Action: ConsentAction.Give })
        {
            Pending = Task.Run(() => RunAsync(() => prompts.GrantAsync(CancellationToken.None)));
        }
    }

    private async Task RunAsync(Func<Task> work)
    {
        try
        {
            await work().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("The insights store could not finish its start or grant work ({ExceptionType})", ex.GetType().Name);
        }
    }
}
