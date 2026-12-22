using System;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using Microsoft.Extensions.Logging;
using Shouldly;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Notifications;
using SessionInsights.Infrastructure.Terminals;
using Xunit;

namespace SessionInsights.Infrastructure.Tests;

/// <summary>What the notification and terminal settings stores write to the log when their file cannot be loaded: never the exception object, which can hold the file path (ADR-0008).</summary>
public sealed class SettingsStoreLoggingTests
{
    private const string Sentinel = "sentinel-user-4f2a";
    private static readonly string DataRoot = $@"C:\Users\{Sentinel}\data";

    private static Microsoft.Extensions.Options.IOptions<SessionInsightsOptions> Options() =>
        Microsoft.Extensions.Options.Options.Create(new SessionInsightsOptions { DataRoot = DataRoot });

    private static MockFileSystem FileSystemWith(string fileName, string content, bool locked)
    {
        var fs = new MockFileSystem();
        var file = fs.Path.Combine(DataRoot, fileName);
        fs.AddFile(file, new MockFileData(content));
        if (locked)
        {
            fs.GetFile(file).AllowedFileShare = FileShare.None;
        }

        return fs;
    }

    [Fact]
    public void NotificationSettings_UnreadableFile_LogsTypeOnly()
    {
        var logger = new ListLogger<NotificationSettingsStore>();

        _ = new NotificationSettingsStore(FileSystemWith("notifications.json", "{}", locked: true), Options(), logger);

        var entry = logger.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Warning);
        entry.Exception.ShouldBeNull(); // an exception object would put the file path and user name in the log
        entry.Properties["ExceptionType"].ShouldBe(nameof(IOException));
        logger.AllText().ShouldNotContain(text => text.Contains(Sentinel, StringComparison.Ordinal));
    }

    [Fact]
    public void NotificationSettings_ReadableFile_LogsNothing()
    {
        var logger = new ListLogger<NotificationSettingsStore>();

        var store = new NotificationSettingsStore(FileSystemWith("notifications.json", """{"enabled":true}""", locked: false), Options(), logger);

        store.Enabled.ShouldBeTrue();
        logger.Entries.ShouldBeEmpty();
    }

    [Fact]
    public void TerminalSettings_UnreadableFile_LogsTypeOnly()
    {
        var logger = new ListLogger<TerminalSettingsStore>();

        _ = new TerminalSettingsStore(FileSystemWith("settings.json", "{}", locked: true), Options(), logger);

        var entry = logger.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Warning);
        entry.Exception.ShouldBeNull(); // an exception object would put the file path and user name in the log
        entry.Properties["ExceptionType"].ShouldBe(nameof(IOException));
        logger.AllText().ShouldNotContain(text => text.Contains(Sentinel, StringComparison.Ordinal));
    }

    [Fact]
    public void TerminalSettings_ReadableFile_LogsNothing()
    {
        var logger = new ListLogger<TerminalSettingsStore>();

        _ = new TerminalSettingsStore(FileSystemWith("settings.json", "{}", locked: false), Options(), logger);

        logger.Entries.ShouldBeEmpty();
    }
}
