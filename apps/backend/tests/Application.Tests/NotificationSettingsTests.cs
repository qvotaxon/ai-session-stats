using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Shouldly;
using SessionInsights.Application.Notifications;
using SessionInsights.Application.Terminals;
using Xunit;
using SessionInsights.Application.Common;

namespace SessionInsights.Application.Tests;

public sealed class NotificationSettingsTests
{
    private readonly ITerminalSettings terminalSettings = Substitute.For<ITerminalSettings>();
    private readonly ITerminalLauncher launcher = Substitute.For<ITerminalLauncher>();
    private readonly INotificationSettings notificationSettings = Substitute.For<INotificationSettings>();
    private readonly INotificationSettingsWriter writer = Substitute.For<INotificationSettingsWriter>();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_command_stores_the_switch_it_was_given(bool enabled)
    {
        var handler = new UpdateNotificationSettingsCommandHandler(writer);

        await handler.Handle(new UpdateNotificationSettingsCommand(enabled), CancellationToken.None);

        writer.Received(1).SetEnabled(enabled);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_settings_read_carries_the_stored_switch_next_to_the_terminal(bool enabled)
    {
        terminalSettings.Terminal.Returns(TerminalOptions.Cmd);
        launcher.Available().Returns(new[] { TerminalOptions.Cmd });
        notificationSettings.Enabled.Returns(enabled);
        var handler = new GetSettingsQueryHandler(terminalSettings, launcher, notificationSettings, Substitute.For<IWindowsNotificationStateReader>());

        var result = await handler.Handle(new GetSettingsQuery(), CancellationToken.None);

        result.Terminal.ShouldBe(TerminalOptions.Cmd);
        result.Notifications.Enabled.ShouldBe(enabled);
    }
}
