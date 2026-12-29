using System;
using System.IO;
using System.IO.Abstractions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;

namespace SessionInsights.Infrastructure.Insights;

/// <summary>
/// The lock of one insights kind: a lock inside the process and, where <paramref name="path"/> is given, a lock file that other
/// processes respect. It is not re-entrant. Taking it creates the data root and the lock file.
/// </summary>
internal sealed class InsightsKindLock(IFileSystem fs, string? path, ILogger logger)
{
    private const int LockAttempts = 100;
    private static readonly TimeSpan LockRetryDelay = TimeSpan.FromMilliseconds(100);

    private readonly SemaphoreSlim gate = new(1, 1);

    public Task<T> RunAsync<T>(Func<T> action, CancellationToken cancellationToken) =>
        RunAsync(() => Task.FromResult(action()), cancellationToken);

    public async Task<T> RunAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var fileLock = path is null ? null : await AcquireFileLockAsync(path, cancellationToken).ConfigureAwait(false);
            return await action().ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<Stream> AcquireFileLockAsync(string lockPath, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                fs.Directory.CreateDirectory(fs.Path.GetDirectoryName(lockPath)!);
                return fs.FileStream.New(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Delete);
            }
            catch (DirectoryNotFoundException) when (attempt < LockAttempts)
            {
                logger.LogDebug("The data folder was removed while taking a lock; trying again");
            }
            catch (IOException) when (attempt < LockAttempts)
            {
                logger.LogDebug("The lock is held elsewhere; trying again");
                await Task.Delay(LockRetryDelay, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}

/// <summary>
/// The locks of the three insights kinds, apart from their stores, so that the rule of the shared salt can hold all three
/// (ADR-0021, amendment of #619). The fixed order is <c>prompt-records</c>, <c>build-test-outcomes</c>, <c>effort-ratings</c>,
/// then the consent lock. One instance serves the whole process. The constructor touches no file.
/// </summary>
internal sealed class InsightsLocks
{
    public InsightsLocks(IFileSystem fs, IOptions<SessionInsightsOptions> options, ILogger<InsightsLocks> logger)
    {
        var root = options.Value.ResolveDataRoot();
        Prompts = new(fs, fs.Path.Combine(root, OwnInsightsFiles.PromptsLockFileName), logger);
        Outcomes = new(fs, fs.Path.Combine(root, OwnInsightsFiles.OutcomesLockFileName), logger);
        Ratings = new(fs, null, logger);
    }

    public InsightsKindLock Prompts { get; }

    public InsightsKindLock Outcomes { get; }

    /// <summary>In the process only: the ratings are in the database, which has its own file locking.</summary>
    public InsightsKindLock Ratings { get; }

    /// <summary>
    /// Runs <paramref name="action"/> while holding all three locks. The caller holds none of them, because they are not
    /// re-entrant.
    /// </summary>
    public Task<T> AllAsync<T>(Func<T> action, CancellationToken cancellationToken) =>
        Prompts.RunAsync(
            () => Outcomes.RunAsync(() => Ratings.RunAsync(action, cancellationToken), cancellationToken),
            cancellationToken);
}
