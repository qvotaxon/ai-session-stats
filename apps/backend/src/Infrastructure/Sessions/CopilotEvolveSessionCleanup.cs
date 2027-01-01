using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Reports;
using YamlDotNet.Core;
using YamlDotNet.Serialization;

namespace SessionInsights.Infrastructure.Sessions;

/// <summary>
/// Deletes the one Copilot session folder an Evolve analysis or a report run created, found by the id it pre-assigned with
/// --session-id. Every rule fails closed: when any of them cannot be established, nothing is deleted.
/// The folder must be a GUID-named direct child of the child CLI's own session-state folder, must be no link,
/// and its workspace.yaml must name the chosen run's working folder (Evolve or Report, a closed choice) as its cwd. No enumeration, no wildcard.
/// </summary>
internal sealed class CopilotEvolveSessionCleanup(
    IFileSystem fs,
    IOptions<SessionInsightsOptions> options,
    ILogger<CopilotEvolveSessionCleanup> logger) : IEvolveSessionCleanup
{
    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>The time between the deletion after a kill and the second look. Settable for tests.</summary>
    internal TimeSpan SecondLookDelay { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>The wait itself, so that a test can decide what happens during it.</summary>
    internal Func<TimeSpan, CancellationToken, Task> Wait { get; init; } = Task.Delay;

    public bool Exists(string sessionId)
    {
        if (!SessionIdFormat.IsValid(sessionId))
        {
            return false;
        }

        try
        {
            var folder = ResolveSessionFolder(sessionId);
            return folder is not null && (fs.Directory.Exists(folder) || fs.File.Exists(folder));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    public async Task<EvolveSessionCleanupOutcome> RemoveAsync(string sessionId, CleanupWorkingFolder folder, bool existedBeforeRun, CancellationToken cancellationToken)
    {
        string? failure = null;
        EvolveSessionCleanupOutcome outcome;
        try
        {
            outcome = await TryRemoveAsync(sessionId, folder, existedBeforeRun, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            outcome = EvolveSessionCleanupOutcome.Failed;
            failure = ex.GetType().Name;
        }

        Log(sessionId, outcome, failure);
        return outcome;
    }

    public async Task<bool> RemoveAfterKillAsync(string sessionId, CleanupWorkingFolder folder, bool existedBeforeRun, CancellationToken cancellationToken)
    {
        if (!IsGone(await RemoveAsync(sessionId, folder, existedBeforeRun, cancellationToken)))
        {
            return false;
        }

        await Wait(SecondLookDelay, cancellationToken);
        return ConfirmedGone(sessionId) || (IsGone(await RemoveAsync(sessionId, folder, existedBeforeRun, cancellationToken)) && ConfirmedGone(sessionId));
    }

    private static bool IsGone(EvolveSessionCleanupOutcome outcome) =>
        outcome is EvolveSessionCleanupOutcome.Removed or EvolveSessionCleanupOutcome.NotFound;

    private bool ConfirmedGone(string sessionId)
    {
        try
        {
            var folder = ResolveSessionFolder(sessionId);
            return folder is not null && IsNotThere(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    // Only "not found" counts. Exists also says no for a folder the app may not look at or on a lost drive, and that can still be
    // there, so any other answer goes to the caller as an error.
    private bool IsNotThere(string folder)
    {
        try
        {
            fs.File.GetAttributes(folder);
            return false;
        }
        catch (FileNotFoundException)
        {
            return true;
        }
        catch (DirectoryNotFoundException) when (fs.Directory.Exists(fs.Path.GetPathRoot(folder)))
        {
            return true;
        }
    }

    private async Task<EvolveSessionCleanupOutcome> TryRemoveAsync(string sessionId, CleanupWorkingFolder expected, bool existedBeforeRun, CancellationToken cancellationToken)
    {
        if (!SessionIdFormat.IsValid(sessionId))
        {
            return EvolveSessionCleanupOutcome.InvalidId;
        }

        if (existedBeforeRun)
        {
            return EvolveSessionCleanupOutcome.ExistedBeforeRun;
        }

        var folder = ResolveSessionFolder(sessionId);
        if (folder is null)
        {
            return EvolveSessionCleanupOutcome.OutsideRoot;
        }

        if (IsNotThere(folder))
        {
            return EvolveSessionCleanupOutcome.NotFound;
        }

        if (fs.File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint))
        {
            return EvolveSessionCleanupOutcome.ReparsePoint;
        }

        var workspace = fs.Path.Combine(folder, "workspace.yaml");
        if (!fs.File.Exists(workspace))
        {
            return EvolveSessionCleanupOutcome.NoWorkspace;
        }

        Dictionary<string, object?>? values;
        try
        {
            var text = await fs.File.ReadAllTextAsync(workspace, cancellationToken);
            values = new DeserializerBuilder().Build().Deserialize<Dictionary<string, object?>>(text);
        }
        catch (YamlException)
        {
            return EvolveSessionCleanupOutcome.Unreadable;
        }

        if (values is null)
        {
            return EvolveSessionCleanupOutcome.Unreadable;
        }

        if (values.TryGetValue("id", out var id) && !string.Equals(id?.ToString(), sessionId, StringComparison.OrdinalIgnoreCase))
        {
            return EvolveSessionCleanupOutcome.IdMismatch;
        }

        if (!values.TryGetValue("cwd", out var cwd) || !IsExpectedWorkingDirectory(cwd?.ToString(), expected))
        {
            return EvolveSessionCleanupOutcome.CwdMismatch;
        }

        DeleteFolder(folder, workspace);
        return EvolveSessionCleanupOutcome.Removed;
    }

    /// <summary>
    /// Deletes what it can when something is in use: the other entries first, then events.jsonl, which holds the prompts and is
    /// always tried. workspace.yaml, the proof that the folder is the app's own, goes only when nothing else is left.
    /// </summary>
    private void DeleteFolder(string folder, string workspace)
    {
        var events = fs.Path.Combine(folder, "events.jsonl");
        Exception? failure = null;
        foreach (var entry in fs.Directory.EnumerateFileSystemEntries(folder).ToArray())
        {
            if (!string.Equals(entry, events, PathComparison) && !string.Equals(entry, workspace, PathComparison))
            {
                failure = TryDeleteEntry(entry) ?? failure;
            }
        }

        if (fs.File.Exists(events) || fs.Directory.Exists(events))
        {
            failure = TryDeleteEntry(events) ?? failure;
        }

        if (failure is null && fs.Directory.EnumerateFileSystemEntries(folder).Any(entry => !string.Equals(entry, workspace, PathComparison)))
        {
            failure = new IOException("Something was written to the folder while it was being deleted.");
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo.Throw(failure);
        }

        fs.File.Delete(workspace);
        fs.Directory.Delete(folder, recursive: true);
    }

    /// <summary>Deletes one file, link or folder and goes on after a failure inside a folder. A link is removed itself and never followed. An entry whose listed path is not its full path stays, and counts as a failure.</summary>
    private Exception? TryDeleteEntry(string path)
    {
        try
        {
            if (!string.Equals(fs.Path.GetFullPath(path), path, PathComparison))
            {
                return new IOException("An entry is only deleted under its full path.");
            }

            var attributes = fs.File.GetAttributes(path);
            if (!attributes.HasFlag(FileAttributes.Directory))
            {
                fs.File.Delete(path);
                return null;
            }

            Exception? failure = null;
            if (!attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                foreach (var entry in fs.Directory.EnumerateFileSystemEntries(path).ToArray())
                {
                    failure = TryDeleteEntry(entry) ?? failure;
                }
            }

            if (failure is null)
            {
                fs.Directory.Delete(path, recursive: false);
            }

            return failure;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex;
        }
    }

    /// <summary>The session folder directly under the child's session-state folder, or null when the root is not rooted or the id escapes it.</summary>
    private string? ResolveSessionFolder(string sessionId)
    {
        var root = fs.Path.Combine(options.Value.ResolveCopilotHome(), "session-state");
        if (!fs.Path.IsPathFullyQualified(root))
        {
            return null;
        }

        var folder = fs.Path.GetFullPath(fs.Path.Combine(root, sessionId));
        var parent = fs.Path.GetDirectoryName(folder);
        return parent is not null && string.Equals(TrimSeparators(parent), TrimSeparators(fs.Path.GetFullPath(root)), PathComparison)
            ? folder
            : null;
    }

    // The only source of the expected folder: two constants chosen by a closed enum, never a caller-supplied path.
    private static string WorkingDirectoryOf(CleanupWorkingFolder choice) => choice switch
    {
        CleanupWorkingFolder.Evolve => SkillAnalysisActivity.WorkingDirectory,
        CleanupWorkingFolder.Report => ReportActivityTracker.WorkingDirectory,
        _ => throw new ArgumentOutOfRangeException(nameof(choice), choice, "Unknown working folder choice"),
    };

    private static bool IsExpectedWorkingDirectory(string? cwd, CleanupWorkingFolder choice) =>
        !string.IsNullOrWhiteSpace(cwd)
        && string.Equals(TrimSeparators(cwd), TrimSeparators(WorkingDirectoryOf(choice)), PathComparison);

    private static string TrimSeparators(string path) => path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    // Only the app's own session id, the outcome and an exception type name: never a path, a workspace value or a message.
    private void Log(string sessionId, EvolveSessionCleanupOutcome outcome, string? exceptionType)
    {
        var id = SessionIdFormat.IsValid(sessionId) ? sessionId : "(invalid)";
        if (outcome == EvolveSessionCleanupOutcome.Removed)
        {
            logger.LogInformation("Removed the Copilot session {SessionId} of an Evolve or report run", id);
        }
        else if (exceptionType is null)
        {
            logger.LogWarning("Kept the Copilot session {SessionId} of an Evolve or report run: {Outcome}", id, outcome);
        }
        else
        {
            logger.LogWarning("Kept the Copilot session {SessionId} of an Evolve or report run: {Outcome} ({ExceptionType})", id, outcome, exceptionType);
        }
    }
}
