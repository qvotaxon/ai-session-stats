using System;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using Microsoft.Extensions.Logging;
using Shouldly;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Sessions;
using Xunit;

namespace SessionInsights.Infrastructure.Tests;

/// <summary>What the excluded sessions store writes to the log when its file cannot be loaded: never the exception object, which can hold the file path (ADR-0008).</summary>
public sealed class ExcludedSessionsStoreLoggingTests
{
    private const string Sentinel = "sentinel-user-4f2a";

    private static ExcludedSessionsStore Store(MockFileSystem fs, ListLogger<ExcludedSessionsStore> logger) =>
        new(fs, Microsoft.Extensions.Options.Options.Create(new SessionInsightsOptions { DataRoot = $@"C:\Users\{Sentinel}\data" }), logger);

    [Fact]
    public void Load_UnreadableFile_LogsTypeOnly()
    {
        var fs = new MockFileSystem();
        var file = $@"C:\Users\{Sentinel}\data\excluded-sessions.json";
        fs.AddFile(file, new MockFileData("[]"));
        fs.GetFile(file).AllowedFileShare = FileShare.None;
        var logger = new ListLogger<ExcludedSessionsStore>();

        _ = Store(fs, logger);

        var entry = logger.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Warning);
        entry.Exception.ShouldBeNull(); // an exception object would put the file path and user name in the log
        entry.Properties["ExceptionType"].ShouldBe(nameof(IOException));
        logger.AllText().ShouldNotContain(text => text.Contains(Sentinel, StringComparison.Ordinal));
    }

    [Fact]
    public void Load_ReadableFile_LogsNothing()
    {
        var fs = new MockFileSystem();
        fs.AddFile($@"C:\Users\{Sentinel}\data\excluded-sessions.json", new MockFileData("""["a"]"""));
        var logger = new ListLogger<ExcludedSessionsStore>();

        Store(fs, logger).Contains("a").ShouldBeTrue();

        logger.Entries.ShouldBeEmpty();
    }
}
