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

    public async Task<ProcessResult> RunAsync(ProcessSpec spec, CancellationToken cancellationToken)
    {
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

        var stdout = spec.CaptureOutput ? ReadCappedAsync(process.StandardOutput) : Task.FromResult(string.Empty);
        var stderr = spec.CaptureOutput ? ReadCappedAsync(process.StandardError) : Task.FromResult(string.Empty);

        try
        {
            if (spec.StandardInput is not null)
            {
                await process.StandardInput.WriteAsync(spec.StandardInput.AsMemory(), cancellationToken);
            }

            if (spec.CaptureOutput)
            {
                process.StandardInput.Close();
            }

            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            KillTree(process);
            throw;
        }
        catch (IOException)
        {
            KillTree(process);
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
