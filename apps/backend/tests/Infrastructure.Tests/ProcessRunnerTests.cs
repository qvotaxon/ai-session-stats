using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Reports;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests;

public sealed class ProcessRunnerTests
{
    private static readonly string FileName = OperatingSystem.IsWindows() ? "cmd.exe" : "/usr/bin/env";
    private static readonly string[] Arguments = OperatingSystem.IsWindows() ? ["/d", "/c", "set"] : [];

    [Fact]
    public async Task Removes_the_named_inherited_variable_and_keeps_the_others()
    {
        var suffix = Guid.NewGuid().ToString("N");
        var removed = $"SI_RM_{suffix}";
        var kept = $"SI_KEEP_{suffix}";
        Environment.SetEnvironmentVariable(removed, "x");
        Environment.SetEnvironmentVariable(kept, "y");
        try
        {
            // Windows environment names are case-insensitive, so a lower-case name must still remove it.
            var name = OperatingSystem.IsWindows() ? removed.ToLowerInvariant() : removed;

            var result = await new ProcessRunner().RunAsync(
                new ProcessSpec(FileName, Arguments, Path.GetTempPath(), null, null, [name]),
                TestContext.Current.CancellationToken);

            result.ExitCode.ShouldBe(0);
            result.StdOut.ShouldNotContain(removed, Case.Insensitive);
            result.StdOut.ShouldContain(kept);
        }
        finally
        {
            Environment.SetEnvironmentVariable(removed, null);
            Environment.SetEnvironmentVariable(kept, null);
        }
    }

    [Fact]
    public async Task Removal_wins_over_a_variable_set_for_the_child()
    {
        var name = $"SI_BOTH_{Guid.NewGuid():N}";

        var result = await new ProcessRunner().RunAsync(
            new ProcessSpec(FileName, Arguments, Path.GetTempPath(), new Dictionary<string, string> { [name] = "z" }, null, [name]),
            TestContext.Current.CancellationToken);

        result.ExitCode.ShouldBe(0);
        result.StdOut.ShouldNotContain(name, Case.Insensitive);
    }

    [Fact]
    public async Task Sets_the_fixed_windows_search_variable_for_the_child()
    {
        const string Name = "NoDefaultCurrentDirectoryInExePath";
        var inherited = Environment.GetEnvironmentVariable(Name);
        Environment.SetEnvironmentVariable(Name, "0");
        try
        {
            var result = await new ProcessRunner().RunAsync(
                new ProcessSpec(FileName, Arguments, Path.GetTempPath()),
                TestContext.Current.CancellationToken);

            result.StdOut.ShouldContain($"{Name}=1", Case.Insensitive);
        }
        finally
        {
            Environment.SetEnvironmentVariable(Name, inherited);
        }
    }

    [Fact]
    public async Task Leaves_the_environment_alone_when_nothing_is_to_be_removed()
    {
        var name = $"SI_KEEP_{Guid.NewGuid():N}";
        Environment.SetEnvironmentVariable(name, "y");
        try
        {
            var result = await new ProcessRunner().RunAsync(
                new ProcessSpec(FileName, Arguments, Path.GetTempPath()),
                TestContext.Current.CancellationToken);

            result.StdOut.ShouldContain(name);
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    [Fact]
    public async Task Without_capture_only_the_exit_code_is_known()
    {
        string[] arguments = OperatingSystem.IsWindows() ? ["/d", "/c", "echo hidden& exit 7"] : ["sh", "-c", "exit 7"];

        var result = await new ProcessRunner().RunAsync(
            new ProcessSpec(FileName, arguments, Path.GetTempPath(), CaptureOutput: false),
            TestContext.Current.CancellationToken);

        result.ShouldBe(new ProcessResult(7, "", ""));
    }

    // Claude Code refuses --desktop when its output is redirected, so discarding a redirected stream is not enough (ADR-0030).
    [Theory]
    [InlineData(true, 3)]
    [InlineData(false, 0)]
    public async Task The_child_sees_redirected_streams_only_with_capture(bool capture, int expected)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Uses Windows PowerShell and a Windows console.");
        const string Script = "exit ([int][Console]::IsOutputRedirected + 2 * [int][Console]::IsErrorRedirected)";

        var result = await new ProcessRunner().RunAsync(
            new ProcessSpec("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", Script], Path.GetTempPath(), CaptureOutput: capture),
            TestContext.Current.CancellationToken);

        result.ExitCode.ShouldBe(expected);
    }

    [Fact]
    public async Task Without_capture_standard_input_is_refused() =>
        await Should.ThrowAsync<ArgumentException>(() => new ProcessRunner().RunAsync(
            new ProcessSpec(FileName, Arguments, Path.GetTempPath(), StandardInput: "x", CaptureOutput: false),
            TestContext.Current.CancellationToken));

    // A shell that starts a child which keeps the output open. With wait the shell stays until the child has ended.
    private static ProcessSpec Parent(bool waits, ProcessEndWatch? watch) => OperatingSystem.IsWindows()
        ? new ProcessSpec("cmd.exe", waits ? ["/d", "/c", "ping -n 30 127.0.0.1"] : ["/d", "/c", "start /b ping -n 5 127.0.0.1"], Path.GetTempPath(), EndWatch: watch)
        : new ProcessSpec("/bin/sh", ["-c", waits ? "sleep 30; true" : "sleep 5 &"], Path.GetTempPath(), EndWatch: watch);

    [Fact]
    public async Task A_cancelled_process_tree_is_confirmed_as_ended()
    {
        var watch = new ProcessEndWatch(TimeSpan.FromSeconds(20));
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(700));

        await Should.ThrowAsync<OperationCanceledException>(() => new ProcessRunner().RunAsync(Parent(waits: true, watch), cancel.Token));

        watch.End.ShouldBe(ProcessEnd.Ended);
    }

    [Fact]
    public async Task A_child_that_keeps_the_output_open_does_not_hold_a_cancelled_run()
    {
        // No time to wait, so the end cannot be confirmed unless the output is closed already.
        var watch = new ProcessEndWatch(TimeSpan.Zero);
        var spec = OperatingSystem.IsWindows()
            ? new ProcessSpec("cmd.exe", ["/d", "/c", "start /b ping -n 30 127.0.0.1"], Path.GetTempPath(), EndWatch: watch)
            : new ProcessSpec("/bin/sh", ["-c", "sleep 30 &"], Path.GetTempPath(), EndWatch: watch);
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        var killed = false;
        // The kill leaves the child alone, so the output is certainly still open when the end is judged.
        var runner = new ProcessRunner { KillWatchedTree = _ => killed = true };
        var clock = Stopwatch.StartNew();

        await Should.ThrowAsync<OperationCanceledException>(() => runner.RunAsync(spec, cancel.Token));

        clock.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(15));
        killed.ShouldBeTrue();
        watch.End.ShouldBe(ProcessEnd.Unknown);
    }

    [Fact]
    public async Task The_end_is_not_confirmed_while_a_process_outside_the_tree_holds_the_output()
    {
        // A shim that exited while its CLI still writes. The kill here only waits until the shell has exited by itself, so the child
        // that holds the output always survives it, also on a busy computer.
        var watch = new ProcessEndWatch(TimeSpan.FromSeconds(1));
        var spec = OperatingSystem.IsWindows()
            ? new ProcessSpec("cmd.exe", ["/d", "/c", "start /b ping -n 15 127.0.0.1"], Path.GetTempPath(), EndWatch: watch)
            : new ProcessSpec("/bin/sh", ["-c", "sleep 15 &"], Path.GetTempPath(), EndWatch: watch);
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var shellExited = false;
        var runner = new ProcessRunner { KillWatchedTree = process => shellExited = process.WaitForExit(TimeSpan.FromSeconds(60)) };

        await Should.ThrowAsync<OperationCanceledException>(() => runner.RunAsync(spec, cancel.Token));

        shellExited.ShouldBeTrue();
        watch.End.ShouldBe(ProcessEnd.Unknown);
    }

    public static TheoryData<Exception, ProcessEnd> KillFailures => new()
    {
        { new AggregateException(new System.ComponentModel.Win32Exception(5)), ProcessEnd.Unknown },
        { new System.ComponentModel.Win32Exception(5), ProcessEnd.Unknown },
        { new NotSupportedException(), ProcessEnd.Unknown },
        { new InvalidOperationException("already exited"), ProcessEnd.Ended },
    };

    [Theory]
    [MemberData(nameof(KillFailures), DisableDiscoveryEnumeration = true)]
    public async Task A_kill_that_fails_confirms_no_end_and_hides_no_cancel(Exception failure, ProcessEnd expected)
    {
        var watch = new ProcessEndWatch(TimeSpan.FromSeconds(20));
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var runner = new ProcessRunner
        {
            KillWatchedTree = process =>
            {
                // Really ended, so that only the failure decides the outcome and nothing stays behind.
                process.Kill(entireProcessTree: true);
                throw failure;
            },
        };

        await Should.ThrowAsync<OperationCanceledException>(() => runner.RunAsync(Parent(waits: true, watch), cancel.Token));

        watch.End.ShouldBe(expected);
    }

    [Fact]
    public async Task A_child_that_never_reads_its_input_does_not_hold_a_cancelled_run()
    {
        var watch = new ProcessEndWatch(TimeSpan.FromSeconds(20));
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var spec = Parent(waits: true, watch) with { StandardInput = new string('x', 4 * 1024 * 1024) };
        var clock = Stopwatch.StartNew();

        await Should.ThrowAsync<OperationCanceledException>(() => new ProcessRunner().RunAsync(spec, cancel.Token));

        // The child itself lives for 30 seconds.
        clock.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(20));
        watch.End.ShouldBe(ProcessEnd.Ended);
    }

    [Fact]
    public async Task A_normal_exit_is_an_end()
    {
        var watch = new ProcessEndWatch(TimeSpan.FromSeconds(10));

        (await new ProcessRunner().RunAsync(new ProcessSpec(FileName, Arguments, Path.GetTempPath(), EndWatch: watch), TestContext.Current.CancellationToken)).ExitCode.ShouldBe(0);

        watch.End.ShouldBe(ProcessEnd.Ended);
    }

    [Fact]
    public async Task Nothing_was_started_for_a_missing_program_or_a_run_that_was_already_cancelled()
    {
        var missing = new ProcessEndWatch(TimeSpan.FromSeconds(10));
        await Should.ThrowAsync<System.ComponentModel.Win32Exception>(() => new ProcessRunner().RunAsync(
            new ProcessSpec("si-no-such-program", [], Path.GetTempPath(), EndWatch: missing), TestContext.Current.CancellationToken));
        missing.End.ShouldBe(ProcessEnd.NotStarted);

        var cancelled = new ProcessEndWatch(TimeSpan.FromSeconds(10));
        await Should.ThrowAsync<OperationCanceledException>(() => new ProcessRunner().RunAsync(Parent(waits: true, cancelled), new CancellationToken(canceled: true)));
        cancelled.End.ShouldBe(ProcessEnd.NotStarted);
    }
}
