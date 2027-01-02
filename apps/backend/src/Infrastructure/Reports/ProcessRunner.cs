using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Common;

namespace SessionInsights.Infrastructure.Reports;

internal sealed class ProcessRunner : IProcessRunner
{
    private const int MaxCapturedChars = 8 * 1024 * 1024;

    /// <summary>How the process tree of a run with an end watch is ended. A test replaces it, because a kill that fails cannot be arranged.</summary>
    internal Action<Process> KillWatchedTree { get; init; } = process => process.Kill(entireProcessTree: true);

    public async Task<ProcessResult> RunAsync(ProcessSpec spec, CancellationToken cancellationToken)
    {
        var watch = spec.EndWatch;
        if (watch is not null)
        {
            watch.End = ProcessEnd.NotStarted;
            cancellationToken.ThrowIfCancellationRequested();
        }

        if (!spec.CaptureOutput && spec.StandardInput is not null)
        {
            throw new ArgumentException("Standard input needs a captured process.", nameof(spec));
        }

        var info = new ProcessStartInfo(spec.FileName)
        {
            WorkingDirectory = spec.WorkingDirectory,
            RedirectStandardInput = spec.CaptureOutput,
            RedirectStandardOutput = spec.CaptureOutput,
            RedirectStandardError = spec.CaptureOutput,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        if (spec.CaptureOutput)
        {
            info.StandardOutputEncoding = Encoding.UTF8;
            info.StandardErrorEncoding = Encoding.UTF8;
        }

        // Arguments are always passed as a list, never concatenated into a command line.
        foreach (var argument in spec.Arguments)
        {
            info.ArgumentList.Add(argument);
        }

        // Fixed for every child; set before the caller's variables, so a spec can override it.
        info.Environment["NoDefaultCurrentDirectoryInExePath"] = "1";

        if (spec.Environment is not null)
        {
            foreach (var (key, value) in spec.Environment)
            {
                info.Environment[key] = value;
            }
        }

        // Names only: ProcessStartInfo.Environment is case-insensitive on Windows.
        if (spec.RemoveEnvironment is not null)
        {
            foreach (var key in spec.RemoveEnvironment)
            {
                info.Environment.Remove(key);
            }
        }

        using var process = new Process { StartInfo = info };
        process.Start();
        if (watch is not null)
        {
            watch.End = ProcessEnd.Unknown;
        }

        var stdout = spec.CaptureOutput ? ReadCappedAsync(process.StandardOutput) : Task.FromResult(string.Empty);
        var stderr = spec.CaptureOutput ? ReadCappedAsync(process.StandardError) : Task.FromResult(string.Empty);

        try
        {
            if (spec.StandardInput is not null)
            {
                var write = process.StandardInput.WriteAsync(spec.StandardInput.AsMemory(), cancellationToken);
                // A pipe write that is under way can ignore the token, and a child that never reads would then hold the run for ever.
                await (watch is null ? write : write.WaitAsync(cancellationToken));
            }

            if (spec.CaptureOutput)
            {
                process.StandardInput.Close();
            }

            await process.WaitForExitAsync(cancellationToken);
            if (watch is not null)
            {
                // A child of the process can hold the output open after the process itself has exited.
                await Task.WhenAll(stdout, stderr).WaitAsync(cancellationToken);
                watch.End = ProcessEnd.Ended;
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException)
        {
            if (watch is null)
            {
                KillTree(process);
            }
            else if (TryKillTree(process) && await HasEndedAsync(process, stdout, stderr, watch.MaxWait))
            {
                watch.End = ProcessEnd.Ended;
            }

            throw;
        }

        return new ProcessResult(process.ExitCode, await stdout, await stderr);
    }

    private static void KillTree(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Already exited.
        }
    }

    /// <summary>False when the kill failed, so that a process of the tree may still run. A process that had already exited is no failure.</summary>
    private bool TryKillTree(Process process)
    {
        try
        {
            KillWatchedTree(process);
            return true;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or AggregateException or NotSupportedException)
        {
            return false;
        }
    }

    // The process can be a .cmd shim, so its own exit says nothing about the CLI it started. The output closes only when the last
    // process that holds it has gone.
    private static async Task<bool> HasEndedAsync(Process process, Task stdout, Task stderr, TimeSpan maxWait)
    {
        try
        {
            await Task.WhenAll(process.WaitForExitAsync(CancellationToken.None), stdout, stderr).WaitAsync(maxWait);
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or InvalidOperationException)
        {
            return false;
        }
    }

    private static async Task<string> ReadCappedAsync(StreamReader reader)
    {
        var builder = new StringBuilder();
        var buffer = new char[8192];
        int read;
        while ((read = await reader.ReadAsync(buffer, 0, buffer.Length)) > 0)
        {
            if (builder.Length < MaxCapturedChars)
            {
                builder.Append(buffer, 0, read);
            }
        }

        return builder.ToString();
    }
}
