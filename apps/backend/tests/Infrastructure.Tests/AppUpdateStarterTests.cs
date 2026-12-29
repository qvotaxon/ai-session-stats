using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Updates;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests;

public sealed class AppUpdateStarterTests
{
    private const string AppPath = @"C:\Users\someone\AppData\Local\SessionInsights\app";
    private const string Tag = "v1.2.4";

    private readonly IAppUpdates updates = Substitute.For<IAppUpdates>();
    private readonly IInstallLayout layout = Substitute.For<IInstallLayout>();
    private readonly IReportActivity reports = Substitute.For<IReportActivity>();
    private readonly ISkillAnalysisActivity evolve = Substitute.For<ISkillAnalysisActivity>();
    private readonly IProcessRunner runner = Substitute.For<IProcessRunner>();
    private readonly UpdateStartGate gate = new(TimeProvider.System);

    public AppUpdateStarterTests()
    {
        layout.IsInstalled.Returns(true);
        layout.AppPath.Returns(AppPath);
        updates.Current.Returns(new AppUpdateStatus("1.2.3", "1.2.4", Tag, true, AppUpdateErrors.None, DateTimeOffset.UnixEpoch));
        runner.RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>()).Returns(new ProcessResult(0, "", ""));
    }

    private AppUpdateStarter Create(TimeSpan? timeout = null) => new(
        updates, layout, reports, evolve, gate, runner,
        Options.Create(new SessionInsightsOptions { Port = 5190 }), NullLogger<AppUpdateStarter>.Instance)
    {
        ScriptTimeout = timeout ?? TimeSpan.FromSeconds(60),
    };

    private async Task<ConflictException> Refused(AppUpdateStarter starter, string tag = Tag)
    {
        var thrown = await Should.ThrowAsync<ConflictException>(async () => await starter.StartAsync(tag, TestContext.Current.CancellationToken));
        await runner.DidNotReceive().RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>());
        return thrown;
    }

    [Fact]
    public async Task A_run_start_that_passed_the_gate_but_has_not_begun_yet_stops_the_update_from_starting()
    {
        // The start is registered with the gate, but its activity has not begun: HasActiveRun and HasActiveAnalysis are still false.
        using var start = gate.EnterStart();

        (await Refused(Create())).Message.ShouldBe("A report or Evolve run is still running. Update when it has finished.");
        gate.IsStarting.ShouldBeFalse();
    }

    [Fact]
    public async Task A_run_start_that_comes_after_the_update_was_accepted_is_refused_and_never_begins()
    {
        await Create().StartAsync(Tag, TestContext.Current.CancellationToken);

        Should.Throw<ConflictException>(() => gate.EnterStart()).Message.ShouldBe(UpdateStartGateMessages.Refusal);
    }

    [Fact]
    public async Task The_update_start_is_accepted_again_once_the_registered_run_start_is_over()
    {
        var start = gate.EnterStart();
        await Refused(Create());
        start.Dispose();

        await Create().StartAsync(Tag, TestContext.Current.CancellationToken);

        gate.IsStarting.ShouldBeTrue();
    }

    [Fact]
    public async Task A_source_install_cannot_update_itself()
    {
        layout.IsInstalled.Returns(false);

        (await Refused(Create())).Message.ShouldBe("This installation cannot update itself. Install a release build first.");
        gate.IsStarting.ShouldBeFalse();
    }

    [Fact]
    public async Task Nothing_available_is_refused()
    {
        updates.Current.Returns(new AppUpdateStatus("1.2.3", "1.2.3", "v1.2.3", false, AppUpdateErrors.None, DateTimeOffset.UnixEpoch));

        (await Refused(Create())).Message.ShouldBe("The available update changed. Check again.");
        gate.IsStarting.ShouldBeFalse();
    }

    [Fact]
    public async Task A_tag_other_than_the_available_one_is_refused()
    {
        (await Refused(Create(), "v9.9.9")).Message.ShouldBe("The available update changed. Check again.");
        gate.IsStarting.ShouldBeFalse();
    }

    [Fact]
    public async Task A_second_start_while_one_is_starting_is_refused()
    {
        gate.TryMarkStarting().ShouldBeTrue();

        (await Refused(Create())).Message.ShouldBe("An update is already starting.");
    }

    [Fact]
    public async Task An_active_report_run_refuses_the_start_and_leaves_the_gate_open()
    {
        reports.HasActiveRun.Returns(true);

        (await Refused(Create())).Message.ShouldBe("A report or Evolve run is still running. Update when it has finished.");
        gate.IsStarting.ShouldBeFalse();
    }

    [Fact]
    public async Task An_active_evolve_run_refuses_the_start_and_leaves_the_gate_open()
    {
        evolve.HasActiveAnalysis.Returns(true);

        (await Refused(Create())).Message.ShouldBe("A report or Evolve run is still running. Update when it has finished.");
        gate.IsStarting.ShouldBeFalse();
    }

    [Fact]
    public async Task An_accepted_start_runs_the_script_with_an_argument_list_from_the_temp_folder_and_keeps_the_gate_closed()
    {
        ProcessSpec? seen = null;
        runner.RunAsync(Arg.Do<ProcessSpec>(s => seen = s), Arg.Any<CancellationToken>()).Returns(new ProcessResult(0, "", ""));

        await Create().StartAsync(Tag, TestContext.Current.CancellationToken);

        seen.ShouldNotBeNull();
        seen.FileName.ShouldBe(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"));
        seen.Arguments.ShouldBe(
        [
            "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
            "-File", Path.Combine(AppPath, "start-update.ps1"),
            "-ExpectedTag", Tag, "-InstallPath", AppPath, "-Port", "5190",
        ]);
        seen.WorkingDirectory.ShouldBe(Path.GetTempPath());
        // Not an AI call (#873).
        seen.StandardInput.ShouldBeNull();
        gate.IsStarting.ShouldBeTrue();
    }

    [Fact]
    public async Task A_double_click_starts_at_most_one_update()
    {
        var starter = Create();
        await starter.StartAsync(Tag, TestContext.Current.CancellationToken);

        (await Refused2(starter)).Message.ShouldBe("An update is already starting.");
        await runner.Received(1).RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>());
    }

    private static async Task<ConflictException> Refused2(AppUpdateStarter starter) =>
        await Should.ThrowAsync<ConflictException>(async () => await starter.StartAsync(Tag, TestContext.Current.CancellationToken));

    [Fact]
    public async Task A_script_that_exits_non_zero_gives_the_fixed_text_and_opens_the_gate_again()
    {
        runner.RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>()).Returns(new ProcessResult(4, "secret output C:\\path", ""));

        var thrown = await Should.ThrowAsync<UnprocessableException>(async () =>
            await Create().StartAsync(Tag, TestContext.Current.CancellationToken));

        thrown.Message.ShouldBe("Could not start the update (Task Scheduler refused it). Nothing was changed.");
        gate.IsStarting.ShouldBeFalse();
        gate.TryMarkStarting().ShouldBeTrue();
    }

    [Fact]
    public async Task A_script_that_runs_too_long_is_cancelled_with_the_servers_own_token_and_gives_the_fixed_text()
    {
        CancellationToken scriptToken = default;
        runner.RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            scriptToken = call.Arg<CancellationToken>();
            return Task.Delay(Timeout.Infinite, scriptToken).ContinueWith<ProcessResult>(_ => throw new OperationCanceledException(scriptToken), TaskScheduler.Default);
        });

        var thrown = await Should.ThrowAsync<UnprocessableException>(async () =>
            await Create(TimeSpan.FromMilliseconds(150)).StartAsync(Tag, TestContext.Current.CancellationToken));

        thrown.Message.ShouldBe("Could not start the update (Task Scheduler refused it). Nothing was changed.");
        scriptToken.IsCancellationRequested.ShouldBeTrue();
        gate.IsStarting.ShouldBeFalse();
    }

    [Fact]
    public async Task A_caller_that_leaves_does_not_cancel_the_script()
    {
        var release = new TaskCompletionSource<ProcessResult>();
        CancellationToken scriptToken = default;
        runner.RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            scriptToken = call.Arg<CancellationToken>();
            return release.Task;
        });
        using var leaving = new CancellationTokenSource();

        var start = Create().StartAsync(Tag, leaving.Token);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        await leaving.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => start);

        scriptToken.IsCancellationRequested.ShouldBeFalse();
        scriptToken.ShouldNotBe(leaving.Token);
        release.SetResult(new ProcessResult(0, "", ""));
        await Task.Delay(100, TestContext.Current.CancellationToken);
        gate.IsStarting.ShouldBeTrue();
    }

    [Fact]
    public async Task A_script_that_fails_after_the_caller_left_still_opens_the_gate()
    {
        var release = new TaskCompletionSource<ProcessResult>();
        runner.RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>()).Returns(release.Task);
        using var leaving = new CancellationTokenSource();

        var start = Create().StartAsync(Tag, leaving.Token);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        await leaving.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => start);
        release.SetResult(new ProcessResult(4, "", ""));
        await Task.Delay(100, TestContext.Current.CancellationToken);

        gate.IsStarting.ShouldBeFalse();
    }

    private static AppUpdateStatus Offer(string version, string error = AppUpdateErrors.None) =>
        new("1.2.3", version, "v" + version, true, error, DateTimeOffset.UnixEpoch);

    // The live check replaces what Current answers, as the real one does.
    private void TheLiveCheckAnswers(AppUpdateStatus status) =>
        updates.CheckNowAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            updates.Current.Returns(status);
            return new AppUpdateCheckResult(status, Fresh: true);
        });

    [Fact]
    public async Task StartAsync_WhenTheLiveCheckFindsANewerRelease_RefusesAndBlocksNothing()
    {
        TheLiveCheckAnswers(Offer("1.2.5"));

        (await Refused(Create())).Message.ShouldBe("The available update changed. Check again.");

        gate.IsStarting.ShouldBeFalse();
        using var run = gate.EnterStart();
    }

    [Fact]
    public async Task StartAsync_WhenTheLiveCheckFindsTheSameRelease_Starts()
    {
        TheLiveCheckAnswers(Offer("1.2.4"));

        await Create().StartAsync(Tag, TestContext.Current.CancellationToken);

        await updates.Received(1).CheckNowAsync(Arg.Any<CancellationToken>());
        await runner.Received(1).RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StartAsync_WhenTheLiveCheckFails_StartsAndLeavesTheDecisionToTheUpdater()
    {
        TheLiveCheckAnswers(Offer("1.2.4", AppUpdateErrors.Unreachable));

        await Create().StartAsync(Tag, TestContext.Current.CancellationToken);

        await updates.Received(1).CheckNowAsync(Arg.Any<CancellationToken>());
        await runner.Received(1).RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StartAsync_WhenTheLiveCheckThrows_Starts()
    {
        updates.CheckNowAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<AppUpdateCheckResult>(new IOException("broken stream")));

        await Create().StartAsync(Tag, TestContext.Current.CancellationToken);

        await updates.Received(1).CheckNowAsync(Arg.Any<CancellationToken>());
        await runner.Received(1).RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>());
    }
}
