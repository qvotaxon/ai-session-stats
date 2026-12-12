using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SessionInsights.Application.Common;
using SessionInsights.Application.Notifications;
using SessionInsights.Application.Terminals;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests;

/// <summary>The one settings write: it validates everything before it writes anything, so a rejected request changes nothing.</summary>
public sealed class ApplySettingsTests
{
    private readonly ITerminalSettings terminalSettings = Substitute.For<ITerminalSettings>();
    private readonly ITerminalLauncher launcher = Substitute.For<ITerminalLauncher>();
    private readonly INotificationSettings notificationSettings = Substitute.For<INotificationSettings>();
    private readonly INotificationSettingsWriter writer = Substitute.For<INotificationSettingsWriter>();
    private readonly IWindowsNotificationStateReader windowsState = Substitute.For<IWindowsNotificationStateReader>();

    private ApplySettingsCommandHandler Handler() => new(terminalSettings, writer, launcher, notificationSettings, windowsState);

    [Theory]
    [InlineData(null, null)]
    [InlineData("calc.exe", null)]
    [InlineData("calc.exe", true)]
    [InlineData("", false)]
    public async Task A_request_that_sets_nothing_or_names_an_unsupported_terminal_is_rejected_and_writes_nothing(string? terminal, bool? enabled)
    {
        var handler = Handler();

        var error = await Should.ThrowAsync<RequestValidationException>(async () =>
            await handler.Handle(new ApplySettingsCommand(terminal, enabled), CancellationToken.None));

        error.Message.ShouldBe("terminal is not a supported option.");
        terminalSettings.DidNotReceiveWithAnyArgs().SetTerminal(default!);
        writer.DidNotReceiveWithAnyArgs().SetEnabled(default);
    }

    [Fact]
    public async Task An_unsupported_terminal_with_a_changed_switch_leaves_both_unchanged()
    {
        var handler = Handler();

        await Should.ThrowAsync<RequestValidationException>(async () =>
            await handler.Handle(new ApplySettingsCommand("calc.exe", true), CancellationToken.None));

        terminalSettings.DidNotReceiveWithAnyArgs().SetTerminal(default!);
        writer.DidNotReceiveWithAnyArgs().SetEnabled(default);
    }

    [Fact]
    public async Task A_request_with_both_fields_sets_both_and_returns_the_settings()
    {
        terminalSettings.Terminal.Returns(TerminalOptions.Cmd);
        launcher.Available().Returns([TerminalOptions.Cmd]);
        notificationSettings.Enabled.Returns(true);

        var result = await Handler().Handle(new ApplySettingsCommand(TerminalOptions.Cmd, true), CancellationToken.None);

        terminalSettings.Received(1).SetTerminal(TerminalOptions.Cmd);
        writer.Received(1).SetEnabled(true);
        result.Terminal.ShouldBe(TerminalOptions.Cmd);
        result.Notifications.Enabled.ShouldBeTrue();
    }

    [Fact]
    public async Task A_request_with_only_the_switch_does_not_touch_the_terminal()
    {
        await Handler().Handle(new ApplySettingsCommand(null, false), CancellationToken.None);

        writer.Received(1).SetEnabled(false);
        terminalSettings.DidNotReceiveWithAnyArgs().SetTerminal(default!);
    }

    [Fact]
    public async Task A_request_with_only_the_terminal_does_not_touch_the_switch()
    {
        await Handler().Handle(new ApplySettingsCommand(TerminalOptions.Pwsh, null), CancellationToken.None);

        terminalSettings.Received(1).SetTerminal(TerminalOptions.Pwsh);
        writer.DidNotReceiveWithAnyArgs().SetEnabled(default);
    }

    [Fact]
    public async Task When_the_switch_cannot_be_stored_the_failure_surfaces_and_the_terminal_is_the_only_change()
    {
        writer.When(w => w.SetEnabled(true)).Throw(new IOException("disk full"));

        await Should.ThrowAsync<IOException>(async () =>
            await Handler().Handle(new ApplySettingsCommand(TerminalOptions.Cmd, true), CancellationToken.None));

        terminalSettings.Received(1).SetTerminal(TerminalOptions.Cmd);
    }
}
