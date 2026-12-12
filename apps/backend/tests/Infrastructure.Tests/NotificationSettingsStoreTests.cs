using System;
using System.IO;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;
using SessionInsights.Application.Terminals;
using SessionInsights.Infrastructure.Notifications;
using SessionInsights.Infrastructure.Terminals;
using Xunit;
using static SessionInsights.Infrastructure.Tests.TestSupport;

namespace SessionInsights.Infrastructure.Tests;

public sealed class NotificationSettingsStoreTests
{
    private readonly MockFileSystem fs = new();

    private string StorePath => fs.Path.Combine(Options().Value.ResolveDataRoot(), "notifications.json");

    private NotificationSettingsStore Store() => new(fs, Options(), NullLogger<NotificationSettingsStore>.Instance);

    [Fact]
    public void The_switch_is_off_when_no_file_exists()
    {
        Store().Enabled.ShouldBeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_switch_round_trips_across_instances(bool enabled)
    {
        Store().SetEnabled(enabled);

        Store().Enabled.ShouldBe(enabled);
    }

    [Fact]
    public void The_file_holds_only_the_switch()
    {
        Store().SetEnabled(true);

        fs.File.ReadAllText(StorePath).ShouldBe("""{"enabled":true}""");
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{"enabled":"yes"}""")]
    [InlineData("""{"enabled":1}""")]
    [InlineData("""{"other":true}""")]
    [InlineData("""{"enabled":tru""")]
    public void A_corrupt_or_unexpected_file_gives_off(string content)
    {
        fs.AddFile(StorePath, new MockFileData(content));

        Store().Enabled.ShouldBeFalse();
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public void An_unreadable_file_gives_off(Type failure)
    {
        var unreadable = Substitute.For<IFileSystem>();
        unreadable.Path.Combine(Arg.Any<string>(), Arg.Any<string>()).Returns("notifications.json");
        unreadable.File.Exists("notifications.json").Returns(true);
        unreadable.File.ReadAllText("notifications.json").Returns(_ => throw (Exception)Activator.CreateInstance(failure)!);

        new NotificationSettingsStore(unreadable, Options(), NullLogger<NotificationSettingsStore>.Instance).Enabled.ShouldBeFalse();
    }

    [Fact]
    public void Writing_the_switch_leaves_the_terminal_setting_alone_and_the_other_way_round()
    {
        var terminalStore = new TerminalSettingsStore(fs, Options(), NullLogger<TerminalSettingsStore>.Instance);
        terminalStore.SetTerminal(TerminalOptions.Cmd);
        var terminalFile = fs.File.ReadAllText(fs.Path.Combine(Options().Value.ResolveDataRoot(), "settings.json"));

        Store().SetEnabled(true);

        fs.File.ReadAllText(fs.Path.Combine(Options().Value.ResolveDataRoot(), "settings.json")).ShouldBe(terminalFile);
        new TerminalSettingsStore(fs, Options(), NullLogger<TerminalSettingsStore>.Instance).Terminal.ShouldBe(TerminalOptions.Cmd);

        terminalStore.SetTerminal(TerminalOptions.Pwsh);

        fs.File.ReadAllText(StorePath).ShouldBe("""{"enabled":true}""");
        Store().Enabled.ShouldBeTrue();
    }
}
