using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Reports;

namespace SessionInsights.Infrastructure.Sessions;

/// <summary>
/// In-memory index of all sessions, rebuilt incrementally: a session is only re-parsed when the signature
/// (path + mtime + size of its files) changed. Report forks are never part of the result.
/// </summary>
internal sealed class SessionIndex(
    IEnumerable<ISessionSourceReader> readers,
    IExcludedSessions excluded,
    IReportActivity activity,
    ISkillAnalysisActivity skillAnalysis,
    IOptions<SessionInsightsOptions> options,
    TimeProvider clock,
    ILogger<SessionIndex> logger) : ISessionIndex, IExcludedSessionList
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<string, (string Signature, Session? Session)> cache = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<Session>? snapshot;
    private DateTimeOffset refreshedAt;

    public async ValueTask<IReadOnlyList<Session>> GetAllAsync(CancellationToken cancellationToken)
    {
        await EnsureFreshAsync(cancellationToken);
        return [.. snapshot!.Where(s => !IsFilteredOut(s))];
    }

    public async ValueTask<IReadOnlyList<SessionKeyRef>> GetExcludedAsync(CancellationToken cancellationToken)
    {
        await EnsureFreshAsync(cancellationToken);
        var recognised = snapshot!.Where(IsFilteredOut).Select(s => new SessionKeyRef(SourceText(s.Source), s.Id));

        // A recorded id has no source and needs no transcript: stored rows are removed also after the CLI has deleted it.
        var recorded = excluded.List().SelectMany(id => Enum.GetValues<SessionSource>().Select(source => new SessionKeyRef(SourceText(source), id)));
        return [.. recognised.Union(recorded)];
    }

    private static string SourceText(SessionSource source) => source.ToString().ToLowerInvariant();

    private bool IsFilteredOut(Session s) => excluded.Contains(s.Id) || s.LooksLikeReportFork || IsSkillAnalysisSession(s);

    public async ValueTask<Session?> FindAsync(string id, CancellationToken cancellationToken) =>
        (await GetAllAsync(cancellationToken)).FirstOrDefault(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    private async Task EnsureFreshAsync(CancellationToken cancellationToken)
    {
        if (snapshot is not null && clock.GetUtcNow() - refreshedAt < options.Value.IndexRefreshInterval)
        {
            return;
        }

        await gate.WaitAsync(cancellationToken);
        try
        {
            if (snapshot is not null && clock.GetUtcNow() - refreshedAt < options.Value.IndexRefreshInterval)
            {
                return;
            }

            await RefreshAsync(cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var runActive = activity.HasActiveRun;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var work = new List<(ISessionSourceReader Reader, SessionFileGroup Group)>();

        foreach (var reader in readers)
        {
            foreach (var group in reader.Discover())
            {
                var key = $"{reader.Source}:{group.SessionId}";
                if (cache.TryGetValue(key, out var entry))
                {
                    seen.Add(key);
                    if (entry.Signature != group.Signature)
                    {
                        work.Add((reader, group));
                    }
                }
                else if (runActive || skillAnalysis.HasActiveAnalysis)
                {
                    // A session file that appears during report or skill analysis is held back until its origin is known.
                    logger.LogDebug("Holding back new {Source} session {SessionId} while a report run or skill analysis is active", reader.Source, group.SessionId);
                }
                else
                {
                    seen.Add(key);
                    work.Add((reader, group));
                }
            }
        }

        var parsed = new (string Key, string Signature, Session? Session)[work.Count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, work.Count),
            new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Math.Min(4, Environment.ProcessorCount)), CancellationToken = cancellationToken },
            (i, ct) =>
            {
                var (reader, group) = work[i];
                parsed[i] = ($"{reader.Source}:{group.SessionId}", group.Signature, reader.Parse(group, now));
                return ValueTask.CompletedTask;
            });

        foreach (var (key, signature, session) in parsed)
        {
            cache[key] = (signature, session);
        }

        foreach (var stale in cache.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            cache.Remove(stale);
        }

        snapshot = [.. cache.Values.Select(v => v.Session).OfType<Session>().DistinctBy(s => s.Id, StringComparer.OrdinalIgnoreCase)];
        RecordOwnSessions();
        refreshedAt = now;
        logger.LogInformation("Session index refreshed: {SessionCount} sessions, {ReparsedCount} parsed", snapshot.Count, work.Count);
    }

    /// <summary>
    /// Records the id of each session in one of the app's own working folders, so that it stays excluded when its transcript is gone.
    /// Every refresh tries the ids that are not recorded yet, so a failed write is tried again.
    /// </summary>
    private void RecordOwnSessions()
    {
        foreach (var session in snapshot!.Where(s => IsSkillAnalysisSession(s) && !excluded.Contains(s.Id)))
        {
            try
            {
                excluded.Add(session.Id);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // No exception object: a file exception names the file path, which holds the user name (ADR-0008).
                logger.LogWarning("Could not record an excluded session ({ExceptionType})", ex.GetType().Name);
            }
        }
    }

    private static bool IsSkillAnalysisSession(Session? session)
    {
        if (session?.Cwd is not { } cwd)
        {
            return false;
        }

        // The folders of Evolve's sessions and of Copilot report sessions (ADR-0002 layer 6): neither is a real session.
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var trimmed = cwd.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.Equals(trimmed, SkillAnalysisActivity.WorkingDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), comparison)
            || string.Equals(trimmed, ReportActivityTracker.WorkingDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), comparison);
    }
}

/// <summary>Initializes application data after the listener starts, then keeps the index warm.</summary>
internal sealed class SessionIndexWarmer(
    IServiceProvider services,
    IHostApplicationLifetime lifetime,
    ApplicationReadiness readiness,
    IOptions<SessionInsightsOptions> options,
    ILogger<SessionIndexWarmer> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = lifetime.ApplicationStarted.Register(() => started.TrySetResult());
        try
        {
            await started.Task.WaitAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        using var timer = new PeriodicTimer(options.Value.IndexRefreshInterval);
        do
        {
            try
            {
                // Restore report exclusions before publishing the initial session snapshot.
                _ = services.GetRequiredService<IReportCoordinator>();
                var index = services.GetRequiredService<ISessionIndex>();
                await index.GetAllAsync(stoppingToken);
                readiness.MarkReady();
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                if (readiness.Status != "ready")
                {
                    readiness.MarkFailed();
                }

                // No exception object: a file exception names the file or path, which holds the user name (ADR-0008).
                logger.LogError("Index refresh failed ({ExceptionType})", ex.GetType().Name);
            }
        }
        while (await WaitAsync(timer, stoppingToken));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try
        {
            return await timer.WaitForNextTickAsync(ct);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
