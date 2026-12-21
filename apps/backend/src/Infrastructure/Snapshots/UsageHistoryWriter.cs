using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SessionInsights.Application.Common;

namespace SessionInsights.Infrastructure.Snapshots;

/// <summary>When the usage history writer starts its next pass (issue #551: batches at most once a minute).</summary>
internal static class WriterSchedule
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    /// <summary>The wait after a pass: the next pass starts no sooner than <see cref="Interval"/> after this pass started, however long the pass took.</summary>
    public static TimeSpan DelayAfterPass(DateTimeOffset passStartedAt, DateTimeOffset now)
    {
        // A clock that was set backwards must not make the writer wait longer than one interval.
        var remaining = passStartedAt + Interval - now;
        return remaining < TimeSpan.Zero ? TimeSpan.Zero : remaining > Interval ? Interval : remaining;
    }
}

/// <summary>
/// Runs <see cref="UsageHistoryPass"/> once a minute (issue #551, ADR-0008). Consent is the only switch, and the pass checks it. It waits
/// until the application is ready, that is until <see cref="SessionIndexWarmer"/> has built the session list once with the report
/// exclusions restored, so that the first pass neither parses every session at the same moment as the warmer nor sees a report fork
/// that the exclusions have not hidden yet. A pass that throws is logged by exception type and never stops the application.
/// </summary>
internal sealed class UsageHistoryWriter(
    UsageHistoryPass pass,
    ApplicationReadiness readiness,
    TimeProvider clock,
    ILogger<UsageHistoryWriter> logger) : BackgroundService
{
    private readonly TaskCompletionSource firstPassEnded = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int passesEnded;

    /// <summary>For tests: completes when the first pass has ended, whatever it did. Without it a test that asserts "nothing was written" could look before the first pass ran.</summary>
    internal Task FirstPassEnded => firstPassEnded.Task;

    /// <summary>For tests: the number of passes that have ended.</summary>
    internal int PassesEnded => Volatile.Read(ref passesEnded);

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
                    logger.LogWarning("A usage history pass failed ({ExceptionType}); the next one runs on schedule", ex.GetType().Name);
                }

                Interlocked.Increment(ref passesEnded);
                firstPassEnded.TrySetResult();
                await Task.Delay(WriterSchedule.DelayAfterPass(startedAt, clock.GetUtcNow()), clock, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The application is stopping.
        }
    }
}
