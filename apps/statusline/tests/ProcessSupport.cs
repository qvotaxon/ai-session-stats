using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace SessionInsights.StatusLine.Tests;

internal sealed record RunResult(int ExitCode, string Output, string Error, bool TimedOut);

// A scratch folder for one test: the data root the exe is told to use and the working folder it is started in. Every process
// started through StatusLineProcess takes one, so no test can reach a real data folder.
internal sealed class TempRoot : IDisposable
{
    public const string Sentinel = "{\"updatedAt\":\"2000-01-01T00:00:00.0000000+00:00\",\"fiveHour\":null,\"sevenDay\":null}";

    private readonly string folder = Path.Combine(Path.GetTempPath(), "si-statusline-proc-" + Guid.NewGuid().ToString("N"));

    public TempRoot()
    {
        Directory.CreateDirectory(WorkDirectory);
    }

    public string DataRoot => Path.Combine(folder, "data");

    public string WorkDirectory => Path.Combine(folder, "cwd");

    public string AllowanceFile => Path.Combine(DataRoot, "claude-allowance.json");

    public void SeedAllowance()
    {
        Directory.CreateDirectory(DataRoot);
        File.WriteAllText(AllowanceFile, Sentinel);
    }

    public string? ReadAllowance() => File.Exists(AllowanceFile) ? File.ReadAllText(AllowanceFile) : null;

    // Everything the run left anywhere in the scratch folder, apart from the data file.
    public IEnumerable<string> Leftovers() =>
        Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Where(f => !string.Equals(f, AllowanceFile, StringComparison.OrdinalIgnoreCase));

    public void Dispose()
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}

internal static class StatusLineProcess
{
    internal const string Variable = "SessionInsights__DataRoot";

    private static readonly TimeSpan RunLimit = TimeSpan.FromSeconds(30);

    // The apphost of the project under test, which the build copies next to the tests.
    internal static string BuiltExe => Path.Combine(AppContext.BaseDirectory, "SessionInsights.StatusLine.exe");

    // Starts the exe with the root as its data root and stdin redirected but still open.
    internal static Process Start(string exe, TempRoot root, params string[] args)
    {
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = root.WorkDirectory,
        };
        info.Environment[Variable] = root.DataRoot;
        foreach (var argument in args)
        {
            info.ArgumentList.Add(argument);
        }

        return Process.Start(info) ?? throw new InvalidOperationException("The executable did not start.");
    }

    // Starts the exe, writes the input to stdin and closes it, and waits.
    internal static RunResult Run(string exe, TempRoot root, byte[] input, params string[] args)
    {
        using var process = Start(exe, root, args);
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        WriteAndClose(process, input);
        return Finish(process, output, error);
    }

    // Starts the exe and never writes to or closes stdin; a run still alive after the limit is killed and reported as timed out.
    internal static (RunResult Result, TimeSpan Elapsed) RunWithStdinOpen(string exe, TempRoot root, TimeSpan limit)
    {
        using var process = Start(exe, root);
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        var stopwatch = Stopwatch.StartNew();
        var finished = process.WaitForExit(limit);
        stopwatch.Stop();
        if (!finished)
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
        }

        return (new RunResult(process.ExitCode, output.Result, error.Result, !finished), stopwatch.Elapsed);
    }

    // Starts one run per input at the same moment and waits for all of them.
    internal static RunResult[] RunTogether(string exe, TempRoot root, byte[][] inputs) =>
        Task.WhenAll(inputs.Select(input => Task.Run(() => Run(exe, root, input)))).GetAwaiter().GetResult();

    // The exe may stop reading (a refusal) before all of a large input is written, which breaks the pipe: that is not an error.
    internal static void WriteAndClose(Process process, byte[] input)
    {
        try
        {
            process.StandardInput.BaseStream.Write(input, 0, input.Length);
            process.StandardInput.Close();
        }
        catch (IOException)
        {
        }
    }

    internal static RunResult Finish(Process process, Task<string> output, Task<string> error)
    {
        var finished = process.WaitForExit(RunLimit);
        if (!finished)
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
        }

        return new RunResult(process.ExitCode, output.Result, error.Result, !finished);
    }
}
