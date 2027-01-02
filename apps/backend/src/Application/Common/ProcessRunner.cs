using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace SessionInsights.Application.Common;

/// <param name="FileName">The executable to start.</param>
/// <param name="Arguments">The argument list, passed as separate elements.</param>
/// <param name="WorkingDirectory">The child's working directory.</param>
/// <param name="Environment">Variables to set for the child.</param>
/// <param name="StandardInput">Text written to the child's standard input, or null for none.</param>
/// <param name="RemoveEnvironment">Names of inherited environment variables to remove from the child. Applied after <paramref name="Environment"/>, so a name in both ends up absent.</param>
/// <param name="CaptureOutput">False for a CLI command that refuses redirected output: the child gets its own hidden console, so <see cref="ProcessResult"/> has only the exit code and <paramref name="StandardInput"/> must be null.</param>
/// <param name="EndWatch">Set by a caller that must know whether the process has really ended. After a kill the runner then waits a bounded time for the end, and the cancellation also covers reading the output. Null keeps the runner from waiting.</param>
public sealed record ProcessSpec(
    string FileName,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory,
    IReadOnlyDictionary<string, string>? Environment = null,
    string? StandardInput = null,
    IReadOnlyCollection<string>? RemoveEnvironment = null,
    bool CaptureOutput = true,
    ProcessEndWatch? EndWatch = null);

/// <summary>What is known about the end of a process.</summary>
public enum ProcessEnd
{
    /// <summary>Not known: the process, or a child of it, may still run.</summary>
    Unknown,

    /// <summary>No process was started.</summary>
    NotStarted,

    /// <summary>The process has ended and nothing holds its output open any more.</summary>
    Ended,
}

/// <summary>
/// Tells the caller of one run how its process ended, also when the run throws. It starts as <see cref="ProcessEnd.Unknown"/>,
/// so a runner that says nothing counts as "may still run".
/// </summary>
/// <param name="maxWait">How long the runner waits for the end after a kill.</param>
public sealed class ProcessEndWatch(TimeSpan maxWait)
{
    /// <summary>The wait of an AI run: shorter than the 30 seconds the host gives its services to stop.</summary>
    public static readonly TimeSpan AiRunWait = TimeSpan.FromSeconds(10);

    public TimeSpan MaxWait { get; } = maxWait;

    public ProcessEnd End { get; set; }
}

public sealed record ProcessResult(int ExitCode, string StdOut, string StdErr);

/// <summary>Runs an external process. Cancellation kills the whole process tree and throws OperationCanceledException.</summary>
public interface IProcessRunner
{
    Task<ProcessResult> RunAsync(ProcessSpec spec, CancellationToken cancellationToken);
}

/// <summary>Resolves a CLI name (or configured path) to an executable path, or null when it cannot be found.</summary>
public interface IExecutableLocator
{
    string? Locate(string nameOrPath);
}
