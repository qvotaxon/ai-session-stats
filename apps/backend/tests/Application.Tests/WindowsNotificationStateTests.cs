using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Shouldly;
using SessionInsights.Application.Common;
using SessionInsights.Application.Notifications;
using SessionInsights.Application.Terminals;
using Xunit;

namespace SessionInsights.Application.Tests;

public sealed class WindowsNotificationStateTests
{
    private readonly ITerminalSettings terminalSettings = Substitute.For<ITerminalSettings>();
    private readonly ITerminalLauncher launcher = Substitute.For<ITerminalLauncher>();
    private readonly INotificationSettings notificationSettings = Substitute.For<INotificationSettings>();
    private readonly IWindowsNotificationStateReader reader = Substitute.For<IWindowsNotificationStateReader>();

    public static TheoryData<WindowsNotificationState, string> Wire => new()
    {
        { WindowsNotificationState.Unknown, "unknown" },
        { WindowsNotificationState.Enabled, "enabled" },
        { WindowsNotificationState.DisabledForApplication, "disabled-for-application" },
        { WindowsNotificationState.DisabledForUser, "disabled-for-user" },
        { WindowsNotificationState.DisabledByGroupPolicy, "disabled-by-group-policy" },
        { WindowsNotificationState.DisabledByManifest, "disabled-by-manifest" },
        { WindowsNotificationState.NotRegistered, "not-registered" },
    };

    [Theory]
    [MemberData(nameof(Wire))]
    public async Task The_settings_read_carries_each_state_as_its_wire_value(WindowsNotificationState state, string wire)
    {
        terminalSettings.Terminal.Returns(TerminalOptions.Cmd);
        launcher.Available().Returns(new[] { TerminalOptions.Cmd });
        notificationSettings.Enabled.Returns(true);
        reader.Read().Returns(state);
        var handler = new GetSettingsQueryHandler(terminalSettings, launcher, notificationSettings, reader);

        var result = await handler.Handle(new GetSettingsQuery(), CancellationToken.None);

        result.Notifications.WindowsState.ShouldBe(wire);
        result.Notifications.Enabled.ShouldBeTrue();
    }

    [Fact]
    public async Task The_settings_write_response_carries_the_state_too()
    {
        terminalSettings.Terminal.Returns(TerminalOptions.Cmd);
        launcher.Available().Returns(new[] { TerminalOptions.Cmd });
        reader.Read().Returns(WindowsNotificationState.DisabledByGroupPolicy);
        var handler = new UpdateSettingsCommandHandler(terminalSettings, launcher, notificationSettings, reader);

        var result = await handler.Handle(new UpdateSettingsCommand(TerminalOptions.Cmd), CancellationToken.None);

        result.Notifications.WindowsState.ShouldBe("disabled-by-group-policy");
    }

    [Fact]
    public void Every_state_has_one_distinct_wire_value_and_a_value_outside_the_list_has_none()
    {
        var all = Enum.GetValues<WindowsNotificationState>();

        all.Select(s => s.ToWire()).Distinct().Count().ShouldBe(all.Length);
        all.Length.ShouldBe(Wire.Count);
        Should.Throw<ArgumentOutOfRangeException>(() => ((WindowsNotificationState)99).ToWire());
    }
}
