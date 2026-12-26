using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Terminals;
using SessionInsights.Infrastructure.Terminals;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests;

/// <summary>Runs the built line in a real shell, through the launcher that npm writes, with made-up programs.</summary>
public sealed class TerminalShellTests : IAsyncDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);
    private const string Variable = "NoDefaultCurrentDirectoryInExePath";
    private const string Id = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";

    // The text npm (cmd-shim) writes for a command whose script starts with "#!/usr/bin/env node".
    private static readonly string NpmLauncher = string.Join(
        "\r\n",
        "@ECHO off",
        "GOTO start",
        ":find_dp0",
        "SET dp0=%~dp0",
        "EXIT /b",
        ":start",
        "SETLOCAL",
        "CALL :find_dp0",
        "",
        "IF EXIST \"%dp0%\\node.exe\" (",
        "  SET \"_prog=%dp0%\\node.exe\"",
        ") ELSE (",
        "  SET \"_prog=node\"",
        "  SET PATHEXT=%PATHEXT:;.JS;=;%",
        ")",
        "",
        "endLocal & goto #_undefined_# 2>NUL || title %COMSPEC% & \"%_prog%\"  \"%dp0%\\node_modules\\@github\\copilot\\npm-loader.js\" %*",
        "");

    private readonly string root = Directory.CreateTempSubdirectory("si-terminal-").FullName;
    private readonly string work;
    private readonly string launcher;
    private readonly string script;

    public TerminalShellTests()
    {
        work = Directory.CreateDirectory(Path.Combine(root, "My Work")).FullName;
        var tools = Directory.CreateDirectory(Path.Combine(root, "npm tools")).FullName;
        launcher = Path.Combine(tools, "copilot.cmd");
        File.WriteAllText(launcher, NpmLauncher);
        script = Directory.CreateDirectory(Path.Combine(tools, "node_modules", "@github", "copilot")).FullName;
        File.WriteAllText(
            Path.Combine(script, "npm-loader.js"),
            "require('fs').writeFileSync(require('path').join(__dirname, 'ran.txt'), process.argv.slice(2).join(' '));\n");
        // npm also writes a file without an extension next to the .cmd one.
        File.WriteAllText(Path.ChangeExtension(launcher, null), "#!/bin/sh\n");
        File.WriteAllText(Path.Combine(work, "node.cmd"), "@echo local> \"%~dp0local.txt\"\r\n");
    }

    public async ValueTask DisposeAsync() => await DeleteAsync(() => Directory.Delete(root, recursive: true));

    private string Ran => Path.Combine(script, "ran.txt");

    private string LocalRan => Path.Combine(work, "local.txt");

    [Theory]
    [InlineData(TerminalOptions.Cmd, ".cmd")]
    [InlineData(TerminalOptions.PowerShell, ".cmd")]
    [InlineData(TerminalOptions.Cmd, "")]
    [InlineData(TerminalOptions.PowerShell, "")]
    public async Task Script_launcher_uses_node_from_the_path_and_leaves_the_shell_as_it_was(string terminal, string extension)
    {
        var isCmd = terminal == TerminalOptions.Cmd;
        var configured = Path.ChangeExtension(launcher, null) + extension;

        // Baseline: the plain line, so the next run has something to compare with.
        await RunShellAsync(isCmd, isCmd
            ? $"/k \"\"{configured}\" --resume={Id}\""
            : $"-NoExit -Command \"& '{configured}' '--resume={Id}'\"");
        // A shell may not wait for the program it starts, so wait for the result. The node.cmd writes once: after its
        // full text is there, nothing of this run can write it again.
        await WaitForAsync(() => TextOf(LocalRan)?.Trim() == "local");
        File.Exists(LocalRan).ShouldBeTrue("baseline: the node.cmd of the working folder should answer");
        File.Exists(Ran).ShouldBeFalse();
        await DeleteAsync(() => File.Delete(LocalRan));

        var command = TerminalCommandBuilder.Build(terminal, "shell.exe", null, work, configured, [$"--resume={Id}"]);

        var state = await RunShellAsync(isCmd, isCmd
            ? TerminalCommandBuilder.JoinCmdArguments(command.Arguments)
            : TerminalCommandBuilder.JoinArguments(command.Arguments));

        var answered = await WaitForAsync(() => TextOf(Ran) == $"--resume={Id}");
        File.Exists(LocalRan).ShouldBeFalse();
        answered.ShouldBeTrue($"the launcher's script did not write its full result within {Limit.TotalSeconds} seconds");
        File.ReadAllText(Ran).ShouldBe($"--resume={Id}");
        state.ShouldBe("gone");
    }

    // The text of the file, or null while it is missing or still being written.
    private static string? TextOf(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static async Task<bool> WaitForAsync(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > Limit)
            {
                return false;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), TestContext.Current.CancellationToken);
        }

        return true;
    }

    // A program that is just ending can still hold a file or folder for a moment.
    private static async Task DeleteAsync(Action delete)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                delete();
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && watch.Elapsed < Limit)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), CancellationToken.None);
            }
        }
    }

    // Starts the shell hidden, asks on standard input whether the variable is still set, and ends it.
    private async Task<string> RunShellAsync(bool isCmd, string arguments)
    {
        var system = Environment.SystemDirectory;
        var file = isCmd ? Path.Combine(system, "cmd.exe") : Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe");
        var stateFile = Path.Combine(work, "state.txt");

        // /d and -NoProfile: no AutoRun command or profile of the machine takes part.
        var start = new ProcessStartInfo(file, (isCmd ? "/d " : "-NoProfile ") + arguments)
        {
            WorkingDirectory = work,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment.Remove(Variable);
        start.Environment["PATH"] = string.Join(Path.PathSeparator, NodeFolder(), system);

        using var process = Process.Start(start)!;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(60));
        var output = process.StandardOutput.ReadToEndAsync(limit.Token);
        var error = process.StandardError.ReadToEndAsync(limit.Token);
        try
        {
            await process.StandardInput.WriteLineAsync(isCmd
                ? $"if defined {Variable} (echo set> state.txt) else (echo gone> state.txt)"
                : $"if (Test-Path Env:{Variable}) {{ Set-Content state.txt set }} else {{ Set-Content state.txt gone }}");
            await process.StandardInput.WriteLineAsync("exit");
            process.StandardInput.Close();
            await process.WaitForExitAsync(limit.Token);
            await Task.WhenAll(output, error);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }

        File.Exists(stateFile).ShouldBeTrue($"the shell did not answer: {await error}");
        var state = (await File.ReadAllTextAsync(stateFile, TestContext.Current.CancellationToken)).Trim();
        File.Delete(stateFile);
        return state;
    }

    private static string NodeFolder() =>
        (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(folder => File.Exists(Path.Combine(folder, "node.exe")))
        ?? throw new InvalidOperationException("This test needs Node.js: no node.exe was found on PATH.");
}
