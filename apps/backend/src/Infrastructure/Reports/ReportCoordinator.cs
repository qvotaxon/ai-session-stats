using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SessionInsights.Application.AiCalls;
using SessionInsights.Application.Common;
using SessionInsights.Domain.Reports;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Sessions;

namespace SessionInsights.Infrastructure.Reports;

internal sealed class ReportActivityTracker : IReportActivity
{
    private int active;

    /// <summary>The dedicated working folder of Copilot report runs, distinct from Evolve's. Not created yet.</summary>
    public static string WorkingDirectory { get; } = Path.Combine(Path.GetTempPath(), "ai-session-stats-report");

    public bool HasActiveRun => Volatile.Read(ref active) > 0;

    public void Begin() => Interlocked.Increment(ref active);

    public void End() => Interlocked.Decrement(ref active);
}

/// <summary>
/// Owns report runs: one active run per session (409 otherwise), a single worker executes them in order through
/// <see cref="IAiCallGate"/>. Runs and markdown are persisted under DataRoot\reports\&lt;sessionId&gt;\v&lt;n&gt;.*.
/// </summary>
internal sealed class ReportCoordinator : IReportCoordinator
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private sealed class RunState(ReportRun run)
    {
        public ReportRun Run { get; } = run;
        public CancellationTokenSource Cancel { get; } = new();
        public bool UserCancelled { get; set; }
        public bool Ended { get; set; }

        /// <summary>Saved with the run when it ends.</summary>
        public SavedCopyState? SavedCopy { get; set; } = SavedCopyState.NotStarted;
    }

    private readonly IFileSystem fs;
    private readonly ISessionIndex index;
    private readonly IExcludedSessions excluded;
    private readonly IAiCallGate aiCalls;
    private readonly IExecutableLocator locator;
    private readonly ReportActivityTracker tracker;
    private readonly IEvolveSessionCleanup cleanup;
    private readonly ICopilotReportDigestBuilder digestBuilder;
    private readonly IOptions<SessionInsightsOptions> options;
    private readonly TimeProvider clock;
    private readonly ILogger<ReportCoordinator> logger;
    private readonly string root;
    private readonly Lock gate = new();
    private readonly Dictionary<string, RunState> runs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Channel<string> queue = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });

    public ReportCoordinator(
        IFileSystem fs,
        ISessionIndex index,
        IExcludedSessions excluded,
        IAiCallGate aiCalls,
        IExecutableLocator locator,
        ReportActivityTracker tracker,
        IEvolveSessionCleanup cleanup,
        ICopilotReportDigestBuilder digestBuilder,
        IOptions<SessionInsightsOptions> options,
        TimeProvider clock,
        ILogger<ReportCoordinator> logger)
    {
        this.fs = fs;
        this.index = index;
        this.excluded = excluded;
        this.aiCalls = aiCalls;
        this.locator = locator;
        this.tracker = tracker;
        this.cleanup = cleanup;
        this.digestBuilder = digestBuilder;
        this.options = options;
        this.clock = clock;
        this.logger = logger;
        root = fs.Path.Combine(options.Value.ResolveDataRoot(), "reports");
        LoadPersistedRuns();
    }

    public ChannelReader<string> Queue => queue.Reader;

    public async Task<ReportRun> StartAsync(string sessionId, CancellationToken cancellationToken)
    {
        if (!SessionIdFormat.IsValid(sessionId))
        {
            throw new RequestValidationException("id must be a GUID.");
        }

        // The index never returns forks or excluded sessions, so those can never be reported.
        var session = await index.FindAsync(sessionId, cancellationToken)
            ?? throw new NotFoundException($"Session {sessionId} was not found.");

        RunState state;
        lock (gate)
        {
            if (runs.Values.Any(r => r.Run.SessionId.Equals(sessionId, StringComparison.OrdinalIgnoreCase) && r.Run.IsActive))
            {
                throw new ConflictException($"A report run for session {sessionId} is already queued or running.", UpdateStartGateMessages.ReportRunningCode);
            }

            var version = runs.Values.Where(r => r.Run.SessionId.Equals(sessionId, StringComparison.OrdinalIgnoreCase)).Select(r => r.Run.Version).DefaultIfEmpty(0).Max() + 1;
            state = new RunState(new ReportRun
            {
                Id = Guid.NewGuid().ToString("D"),
                SessionId = session.Id,
                Version = version,
                Status = ReportStatus.Queued,
                Cli = session.Source,
                Forked = session.Source == SessionSource.Claude,
                StartedAt = clock.GetUtcNow(),
            });
            runs[state.Run.Id] = state;
            tracker.Begin();
            try
            {
                Persist(state.Run);
            }
            catch
            {
                // Not saved, so not started: the CLI would send the session out for a report that may not be kept.
                runs.Remove(state.Run.Id);
                tracker.End();
                throw;
            }
        }

        logger.LogInformation("Report run {RunId} (v{Version}) queued for session {SessionId}", state.Run.Id, state.Run.Version, session.Id);
        await queue.Writer.WriteAsync(state.Run.Id, cancellationToken);
        return state.Run;
    }

    public IReadOnlyList<ReportRun> List(string sessionId)
    {
        lock (gate)
        {
            return [.. runs.Values.Select(s => s.Run).Where(r => r.SessionId.Equals(sessionId, StringComparison.OrdinalIgnoreCase)).OrderByDescending(r => r.Version)];
        }
    }

    public ReportRun? Find(string sessionId, string runId)
    {
        lock (gate)
        {
            return runs.TryGetValue(runId, out var s) && s.Run.SessionId.Equals(sessionId, StringComparison.OrdinalIgnoreCase) ? s.Run : null;
        }
    }

    public ReportStatus? LatestStatus(string sessionId) => List(sessionId).FirstOrDefault()?.Status;

    public async Task<string?> ReadContentAsync(ReportRun run, CancellationToken cancellationToken)
    {
        var path = MarkdownPath(run);
        return fs.File.Exists(path) ? await fs.File.ReadAllTextAsync(path, cancellationToken) : null;
    }

    public ReportRun Cancel(string sessionId, string runId)
    {
        RunState state;
        lock (gate)
        {
            state = runs.TryGetValue(runId, out var s) && s.Run.SessionId.Equals(sessionId, StringComparison.OrdinalIgnoreCase)
                ? s
                : throw new NotFoundException($"Report run {runId} was not found.");
            if (!state.Run.IsActive)
            {
                throw new ConflictException("The report run is not running.");
            }

            state.UserCancelled = true;
        }

        state.Cancel.Cancel();
        logger.LogInformation("Cancellation requested for report run {RunId}", runId);
        return state.Run;
    }

    /// <summary>Executes one queued run. Called by <see cref="ReportWorker"/>; public to the assembly so tests can drive it.</summary>
    public async Task ExecuteAsync(string runId, CancellationToken hostToken)
    {
        RunState state;
        lock (gate)
        {
            if (!runs.TryGetValue(runId, out state!) || state.Ended)
            {
                return;
            }
        }

        var run = state.Run;
        if (state.UserCancelled)
        {
            Finish(state, ReportStatus.Cancelled, null, null, "Cancelled before it started.");
            return;
        }

        lock (gate)
        {
            run.Status = ReportStatus.Running;
            TryPersist(run);
        }

        using var timeout = new CancellationTokenSource(options.Value.ReportTimeout, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(hostToken, state.Cancel.Token, timeout.Token);
        var started = clock.GetTimestamp();

        try
        {
            var session = await index.FindAsync(run.SessionId, linked.Token)
                ?? throw new ReportFailure("The session is no longer available.");
            var cliName = run.Cli == SessionSource.Claude ? options.Value.ClaudeCliPath : options.Value.CopilotCliPath;
            var exe = locator.Locate(cliName) ?? throw new ReportFailure($"CLI '{CliDisplayName.For(cliName)}' was not found.");
            logger.LogInformation("Report run {RunId} using {Cli} resolved to {ExecutableName}", runId, run.Cli, fs.Path.GetFileName(exe));

            // Before the spec is built, which records a Copilot session id: a blocked call leaves no trace.
            if (!aiCalls.Check<SessionReportPurpose>().Allowed)
            {
                throw Blocked();
            }

            ProcessSpec spec;
            string? copilotSessionId = null;
            var watch = new ProcessEndWatch(ProcessEndWatch.AiRunWait);
            if (run.Cli == SessionSource.Claude)
            {
                if (string.IsNullOrWhiteSpace(session.Cwd) || !fs.Directory.Exists(session.Cwd))
                {
                    throw new ReportFailure("The session's working directory no longer exists.");
                }

                spec = new ProcessSpec(exe, BuildClaudeArguments(run), session.Cwd, BuildEnvironment(run));
            }
            else
            {
                // The app's own id, so the session this run creates can be found and removed afterwards.
                copilotSessionId = Guid.NewGuid().ToString("D");
                spec = BuildCopilotSpec(exe, run, session, copilotSessionId);
            }

            // The clean-up runs only when the process has ended, never while it may still run (ADR-0011), and before the run is
            // marked finished, so SessionIndex keeps holding the new folder back while it is removed. CancellationToken.None: the
            // cleanup is short, and skipping it on a late cancel would leave the digest behind.
            state.SavedCopy = copilotSessionId is null ? null : SavedCopyState.NotConfirmed;
            AiCallResult call;
            try
            {
                call = await aiCalls.RunAsync<SessionReportPurpose>(spec with { EndWatch = watch }, linked.Token);
            }
            catch (Exception) when (watch.End == ProcessEnd.NotStarted)
            {
                state.SavedCopy = SavedCopyState.NotStarted;
                throw;
            }
            catch (Exception) when (copilotSessionId is not null && watch.End == ProcessEnd.Ended)
            {
                if (await cleanup.RemoveAfterKillAsync(copilotSessionId, CleanupWorkingFolder.Report, existedBeforeRun: false, CancellationToken.None))
                {
                    state.SavedCopy = SavedCopyState.Deleted;
                }

                throw;
            }

            if (call.Process is not { } result)
            {
                // The gate checks again directly before the start; a block there started nothing.
                state.SavedCopy = SavedCopyState.NotStarted;
                throw Blocked();
            }

            if (copilotSessionId is not null
                && await cleanup.RemoveAsync(copilotSessionId, CleanupWorkingFolder.Report, existedBeforeRun: false, CancellationToken.None) == EvolveSessionCleanupOutcome.Removed)
            {
                state.SavedCopy = SavedCopyState.Deleted;
            }

            lock (gate)
            {
                run.ExitCode = result.ExitCode;
            }

            string markdown;
            if (run.Cli == SessionSource.Claude)
            {
                var (text, forkId, isError) = ParseClaudeOutput(result.StdOut);
                if (forkId is not null)
                {
                    lock (gate)
                    {
                        run.ForkedSessionId = forkId;
                    }

                    RecordFork(forkId);
                }

                if (result.ExitCode != 0 || isError || string.IsNullOrWhiteSpace(text))
                {
                    throw new ReportFailure(result.ExitCode != 0 ? $"The CLI exited with code {result.ExitCode}." : "The CLI returned no report.");
                }

                markdown = text;
            }
            else
            {
                if (result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.StdOut))
                {
                    throw new ReportFailure(result.ExitCode != 0 ? $"The CLI exited with code {result.ExitCode}." : "The CLI returned no report.");
                }

                markdown = result.StdOut.Trim();
            }

            fs.Directory.CreateDirectory(fs.Path.GetDirectoryName(MarkdownPath(run))!);
            await fs.File.WriteAllTextAsync(MarkdownPath(run), markdown, CancellationToken.None);
            Finish(state, ReportStatus.Succeeded, clock.GetElapsedTime(started), result.ExitCode, null);
        }
        catch (OperationCanceledException)
        {
            var elapsed = clock.GetElapsedTime(started);
            if (state.UserCancelled)
            {
                Finish(state, ReportStatus.Cancelled, elapsed, null, "Cancelled by the user.");
            }
            else if (timeout.IsCancellationRequested)
            {
                Finish(state, ReportStatus.Failed, elapsed, null, state.SavedCopy == SavedCopyState.NotStarted ? "The report run timed out." : "The report run timed out. What was already sent cannot be taken back.");
            }
            else
            {
                Finish(state, ReportStatus.Failed, elapsed, null, "interrupted");
            }
        }
        catch (ReportFailure ex)
        {
            logger.LogWarning("Report run {RunId} for {Cli} failed: {Reason}", runId, run.Cli, ex.Message);
            Finish(state, ReportStatus.Failed, clock.GetElapsedTime(started), null, ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // No exception object: a file exception names the file path, which holds the user name (ADR-0008).
            logger.LogError("Report run {RunId} failed unexpectedly ({ExceptionType})", runId, ex.GetType().Name);
            Finish(state, ReportStatus.Failed, clock.GetElapsedTime(started), null, "The report run failed unexpectedly.");
        }
    }

    // Locked down like Evolve: the report needs only the resumed context. --tools, --settings and the MCP config
    // are not restored on resume, so they are passed on every call (ADR-0002 amendment, #52).
    private static string[] BuildClaudeArguments(ReportRun run) =>
        ["-p", ReportConstants.Prompt, "--resume", run.SessionId, "--fork-session", "--output-format", "json", "--tools", "", "--strict-mcp-config", "--no-session-persistence", "--settings", ClaudeRunSettings.Json, "--setting-sources", "user"];

    // Nothing derived from the session goes on the command line (the Windows .cmd shim has cmd.exe parse it again):
    // constants plus the generated id. The instruction and the digest go on standard input (ADR-0002 amendment, #57).
    private ProcessSpec BuildCopilotSpec(string exe, ReportRun run, Session session, string copilotSessionId)
    {
        if (cleanup.Exists(copilotSessionId))
        {
            // --session-id resumes an existing session: launching would append the digest to it.
            throw new ReportFailure("Could not start the report. Try again.");
        }

        RequireEmptyReportFolder();

        if (digestBuilder.Build(session).Text is not { } standardInput)
        {
            throw new ReportFailure("The session could not be prepared for a report.");
        }

        // Last, right before the start: the recorded id keeps this run's session out of every list and the stored
        // history, also when the cleanup cannot remove it (#728).
        try
        {
            excluded.Add(copilotSessionId);
        }
        catch (ExcludedSessionsUnreadableException ex)
        {
            logger.LogWarning("Could not record the report session id ({ExceptionType})", ex.GetType().Name);
            throw new ReportFailure(
                "Could not start the report because a file that Session Insights needs cannot be read. Nothing was deleted. Repair or remove the file excluded-sessions.json, then try again.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // No exception object: a file exception names the file path, which holds the user name (ADR-0008).
            logger.LogWarning("Could not record the report session id ({ExceptionType})", ex.GetType().Name);
            throw new ReportFailure("Could not start the report. Try again.");
        }

        return new ProcessSpec(
            exe,
            [.. CopilotLockdown.Arguments, "--session-id", copilotSessionId],
            ReportActivityTracker.WorkingDirectory,
            BuildEnvironment(run),
            standardInput,
            CopilotLockdown.RemovedEnvironment);
    }

    // The Copilot CLI runs repo-level hooks (.github/hooks, .github/copilot/settings.json, .claude/settings.json) and a
    // .mcp.json server found in its trusted working folder, and it leaves that folder empty itself, so a run starts only in an empty one.
    // Known residual: a same-user attacker can still plant files between this check and the CLI start; same-user write access is the threat model's boundary.
    private void RequireEmptyReportFolder()
    {
        var folder = ReportActivityTracker.WorkingDirectory;
        try
        {
            fs.Directory.CreateDirectory(folder);
            if (fs.File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint))
            {
                logger.LogWarning("Report working folder is a reparse point");
                throw new ReportFailure(ReportFolderRefusal());
            }

            var entryCount = fs.Directory.EnumerateFileSystemEntries(folder).Count();
            if (entryCount > 0)
            {
                logger.LogWarning("Report working folder holds {EntryCount} entries", entryCount);
                throw new ReportFailure(ReportFolderRefusal());
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Report working folder could not be checked ({ExceptionType})", ex.GetType().Name);
            throw new ReportFailure(ReportFolderRefusal());
        }
    }

    private static string ReportFolderRefusal() =>
        $"The report working folder is not empty or cannot be read. Delete the folder named '{Path.GetFileName(ReportActivityTracker.WorkingDirectory)}' inside the system temp folder and try again.";

    private Dictionary<string, string>? BuildEnvironment(ReportRun run)
    {
        var (name, dir) = run.Cli == SessionSource.Claude
            ? ("CLAUDE_CONFIG_DIR", options.Value.ClaudeConfigDir)
            : ("COPILOT_HOME", options.Value.CopilotHome);
        return string.IsNullOrWhiteSpace(dir) ? null : new Dictionary<string, string> { [name] = dir };
    }

    private static (string? Text, string? ForkId, bool IsError) ParseClaudeOutput(string stdout)
    {
        try
        {
            using var doc = JsonDocument.Parse(stdout);
            JsonElement? root = doc.RootElement;
            var forkId = root.Str("session_id");
            return (root.Str("result"), SessionIdFormat.IsValid(forkId) ? forkId : null, root.Bool("is_error") == true);
        }
        catch (JsonException)
        {
            return (null, null, true);
        }
    }

    private void Finish(RunState state, ReportStatus status, TimeSpan? elapsed, int? exitCode, string? error)
    {
        lock (gate)
        {
            if (state.Ended)
            {
                return;
            }

            state.Ended = true;
            var run = state.Run;
            run.Status = status;
            run.FinishedAt = clock.GetUtcNow();
            run.DurationMs = elapsed is { } e ? (long)e.TotalMilliseconds : (long)(run.FinishedAt.Value - run.StartedAt).TotalMilliseconds;
            run.ExitCode = exitCode ?? run.ExitCode;
            run.Error = error;
            run.SavedCopy = state.SavedCopy;
            TryPersist(run);
        }

        // Exclusion (above) is recorded before the activity flag drops, so the index never lists the fork in between.
        tracker.End();
        logger.LogInformation("Report run {RunId} finished as {Status}", state.Run.Id, status);
    }

    private string MarkdownPath(ReportRun run) => fs.Path.Combine(root, run.SessionId, $"v{run.Version}.md");

    private void Persist(ReportRun run)
    {
        var path = fs.Path.Combine(root, run.SessionId, $"v{run.Version}.json");
        fs.Directory.CreateDirectory(fs.Path.GetDirectoryName(path)!);
        fs.File.WriteAllText(path, JsonSerializer.Serialize(run, JsonOptions));
    }

    // For a run that already exists, so a failed write does not stop it. After a restart, a finished run whose last write failed
    // shows as interrupted.
    private void TryPersist(ReportRun run)
    {
        try
        {
            Persist(run);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // No exception object: a file exception names the file path, which holds the user name (ADR-0008).
            logger.LogWarning("Could not save the status of report run {RunId} ({ExceptionType}, 0x{HResult:X8})", run.Id, ex.GetType().Name, ex.HResult);
        }
    }

    // For a fork that already exists, so a failure does not stop the caller. The store records a refused id once the list can be
    // read again, and the id stays in the run's own JSON, from which every start records it (#743).
    private void RecordFork(string forkId)
    {
        try
        {
            excluded.Add(forkId);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Could not record the report session id ({ExceptionType})", ex.GetType().Name);
        }
    }

    private void LoadPersistedRuns()
    {
        if (!fs.Directory.Exists(root))
        {
            return;
        }

        foreach (var file in fs.Directory.EnumerateFiles(root, "v*.json", SearchOption.AllDirectories))
        {
            try
            {
                var run = JsonSerializer.Deserialize<ReportRun>(fs.File.ReadAllText(file), JsonOptions);
                if (run is null || !SessionIdFormat.IsValid(run.SessionId) || !Guid.TryParse(run.Id, out _))
                {
                    continue;
                }

                if (run.IsActive)
                {
                    // A run that waited in the queue started nothing. Of one that was running nobody saw the end.
                    run.SavedCopy = run.Status == ReportStatus.Queued ? SavedCopyState.NotStarted
                        : run.Cli == SessionSource.Copilot ? SavedCopyState.NotConfirmed
                        : null;
                    run.Status = ReportStatus.Failed;
                    run.Error = "interrupted";
                    run.FinishedAt = clock.GetUtcNow();
                    TryPersist(run);
                }

                if (run.ForkedSessionId is not null)
                {
                    RecordFork(run.ForkedSessionId);
                }

                runs[run.Id] = new RunState(run) { Ended = true };
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                // No exception object: a file exception names the file path, which holds the user name (ADR-0008).
                logger.LogWarning("Skipping unreadable report run file {FileName} ({ExceptionType}, 0x{HResult:X8})", fs.Path.GetFileName(file), ex.GetType().Name, ex.HResult);
            }
        }
    }

    private static ReportFailure Blocked() => new("The report was not started because the app may not make this AI call.");

    private sealed class ReportFailure(string message) : Exception(message);
}

internal sealed class ReportWorker(IServiceProvider services, ApplicationReadiness readiness, ILogger<ReportWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await readiness.WaitAsync(stoppingToken);
            var coordinator = services.GetRequiredService<ReportCoordinator>();
            await foreach (var runId in coordinator.Queue.ReadAllAsync(stoppingToken))
            {
                await coordinator.ExecuteAsync(runId, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation("Report worker stopping");
        }
    }
}

