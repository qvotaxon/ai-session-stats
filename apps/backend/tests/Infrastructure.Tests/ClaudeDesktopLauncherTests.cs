using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Terminals;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests;

public sealed class ClaudeDesktopLauncherTests
{
    private const string Id = "11111111-2222-4333-8444-555555555555";
    private static readonly string Folder = Path.GetTempPath();
    private static readonly string Cli = Path.Combine(Path.GetTempPath(), "claude.exe");

    private readonly IExecutableLocator locator = Substitute.For<IExecutableLocator>();
    private readonly IProcessRunner runner = Substitute.For<IProcessRunner>();

    public ClaudeDesktopLauncherTests() => locator.Locate("claude").Returns(Cli);

    private void Opens(int exitCode) =>
        runner.RunAsync(Arg.Is<ProcessSpec>(s => s.Arguments[0] == "--desktop"), Arg.Any<CancellationToken>()).Returns(new ProcessResult(exitCode, "", ""));

    private void HasVersion(string output, int exitCode = 0) =>
        runner.RunAsync(Arg.Is<ProcessSpec>(s => s.Arguments[0] == "--version"), Arg.Any<CancellationToken>()).Returns(new ProcessResult(exitCode, output, ""));

    private Task Open(Architecture architecture = Architecture.X64, TimeSpan? timeout = null, CancellationToken? cancellationToken = null) =>
        new ClaudeDesktopLauncher(
            locator, runner, Options.Create(new SessionInsightsOptions { ClaudeCliPath = "claude" }), NullLogger<ClaudeDesktopLauncher>.Instance)
        {
            Architecture = architecture,
            OpenTimeout = timeout ?? TimeSpan.FromSeconds(20),
        }.OpenAsync(Id, Folder, cancellationToken ?? TestContext.Current.CancellationToken);

    private async Task<string> Refusal(Architecture architecture = Architecture.X64, TimeSpan? timeout = null) =>
        (await Should.ThrowAsync<UnprocessableException>(() => Open(architecture, timeout))).Message;

    [Fact]
    public async Task Runs_the_fixed_command_in_the_session_folder_without_capturing_output()
    {
        Opens(0);

        await Open();

        var spec = (ProcessSpec)runner.ReceivedCalls().Single().GetArguments()[0]!;
        spec.FileName.ShouldBe(Path.GetFullPath(Cli));
        spec.Arguments.ShouldBe(["--desktop", "--resume", Id]);
        spec.WorkingDirectory.ShouldBe(Folder);
        spec.CaptureOutput.ShouldBeFalse();
        spec.StandardInput.ShouldBeNull();
    }

    [Theory]
    [InlineData("2.1.284 (Claude Code)", Architecture.X64, "2.1.284", ClaudeDesktopLauncher.MinimumVersion)]
    [InlineData("2.1.300 (Claude Code)", Architecture.Arm64, "2.1.300", ClaudeDesktopLauncher.MinimumArm64Version)]
    public async Task A_version_that_is_too_old_is_named(string output, Architecture architecture, string version, string minimum)
    {
        Opens(1);
        HasVersion(output);

        (await Refusal(architecture)).ShouldBe(ClaudeDesktopLauncher.TooOld(version, minimum));
    }

    [Theory]
    [InlineData("2.1.285 (Claude Code)", 0)]
    [InlineData("2.1.358 (Claude Code)", 0)]
    [InlineData("something else", 0)]
    [InlineData("1.0.0", 1)]
    public async Task Any_other_refusal_gets_the_general_message(string output, int versionExitCode)
    {
        Opens(1);
        HasVersion(output, versionExitCode);

        (await Refusal()).ShouldBe(ClaudeDesktopLauncher.NotOpened);
    }

    [Fact]
    public async Task A_command_that_does_not_finish_is_cancelled_and_reported()
    {
        runner.RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            await Task.Delay(Timeout.Infinite, call.Arg<CancellationToken>());
            return new ProcessResult(0, "", "");
        });

        (await Refusal(timeout: TimeSpan.FromMilliseconds(50))).ShouldBe(ClaudeDesktopLauncher.TimedOut);
    }

    [Fact]
    public async Task Leaving_the_page_does_not_stop_the_command()
    {
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource<ProcessResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            started.SetResult(call.Arg<CancellationToken>());
            return finished.Task;
        });
        using var request = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var open = Open(cancellationToken: request.Token);
        var commandToken = await started.Task.WaitAsync(TestContext.Current.CancellationToken);

        await request.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => open);
        commandToken.IsCancellationRequested.ShouldBeFalse();
        finished.SetResult(new ProcessResult(0, "", ""));
    }

    [Fact]
    public async Task A_start_failure_does_not_show_its_text()
    {
        runner.RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<ProcessResult>(new Win32Exception(5, @"C:\secret\claude.exe")));

        (await Refusal()).ShouldBe(ClaudeDesktopLauncher.NotOpened);
    }

    [Fact]
    public async Task A_missing_cli_is_reported_without_starting_anything()
    {
        locator.Locate("claude").Returns((string?)null);

        (await Refusal()).ShouldBe(ClaudeDesktopLauncher.NotFound);
        runner.ReceivedCalls().ShouldBeEmpty();
    }
}
