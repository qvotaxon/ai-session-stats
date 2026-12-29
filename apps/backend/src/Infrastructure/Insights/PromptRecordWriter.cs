using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Snapshots;

namespace SessionInsights.Infrastructure.Insights;

/// <summary>
/// Runs <see cref="PromptRecordPass"/> at most once a minute, on the schedule of the usage history writer (#254). It waits until the
/// application is ready, and a pass that throws is logged by exception type and never stops the application.
/// </summary>
internal sealed class PromptRecordWriter(
    PromptRecordPass pass,
    ApplicationReadiness readiness,
    TimeProvider clock,
    ILogger<PromptRecordWriter> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await readiness.WaitAsync(stoppingToken).ConfigureAwait(false);

            while (!stoppingToken.IsCancellationRequested)
            {
                var startedAt = clock.GetUtcNow();
                try
                {
                    await pass.RunAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    // The exception type only: its message can name a path.
                    logger.LogWarning("A prompt record pass failed ({ExceptionType}); the next one runs on schedule", ex.GetType().Name);
                }

                await Task.Delay(WriterSchedule.DelayAfterPass(startedAt, clock.GetUtcNow()), clock, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The application is stopping.
        }
    }
}
