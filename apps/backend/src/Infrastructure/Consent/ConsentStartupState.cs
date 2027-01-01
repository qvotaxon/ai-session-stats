using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SessionInsights.Infrastructure.Consent;

/// <summary>The consent record cannot be opened or is from a newer version, so the start-up work could not be done (#924).</summary>
internal sealed class ConsentRecordUnavailableException()
    : IOException("consents.json cannot be opened or is from a newer version");

/// <summary>
/// Whether the start-up invariant of the consent layer ran to the end (ADR-0008, "Durable writes, pauses and the start order").
/// The usage history writer runs no pass until it has: a start-up that failed and returned normally must not let the writer write
/// next to data that start-up had still to recover or delete. Only a start that failed on a record that could not be used is tried
/// again, by the writer and at most once a minute (#924).
/// </summary>
internal sealed class ConsentStartupState
{
    private static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(1);

    private volatile bool finished;
    private Func<CancellationToken, Task>? retry;
    private DateTimeOffset lastAttempt;

    public bool Finished => finished;

    public void MarkFinished() => finished = true;

    public void RetryLater(Func<CancellationToken, Task> start, DateTimeOffset failedAt)
    {
        retry = start;
        lastAttempt = failedAt;
    }

    /// <summary>True when start-up is finished, now or before.</summary>
    public async Task<bool> TryFinishAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (finished)
        {
            return true;
        }

        if (retry is not { } start || now - lastAttempt < RetryInterval)
        {
            return false;
        }

        lastAttempt = now;
        try
        {
            await start(cancellationToken).ConfigureAwait(false);
        }
        catch (ConsentRecordUnavailableException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Another failure of start stops it until the next start, as before.
            retry = null;
            return false;
        }

        retry = null;
        finished = true;
        return true;
    }
}
