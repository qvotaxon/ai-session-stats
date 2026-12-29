using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.IO.Abstractions.TestingHelpers;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;
using SessionInsights.Application.Common;
using SessionInsights.Application.Reports;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Reports;
using SessionInsights.Infrastructure.Sessions;
using Xunit;
using static SessionInsights.Infrastructure.Tests.TestSupport;

namespace SessionInsights.Infrastructure.Tests;

/// <summary>What the report coordinator writes to the log when a run fails or a run file cannot be read: never the exception object, which can hold a file path (ADR-0008).</summary>
public sealed class ReportCoordinatorLoggingTests
{
    private const string Sentinel = "sentinel-user-4f2a";
    private const string Cwd = @"C:\work\demo";

    private static readonly string DataRoot = $@"C:\Users\{Sentinel}\data";

    private readonly MockFileSystem fs = new();
    private readonly ISessionIndex index = Substitute.For<ISessionIndex>();
    private readonly IProcessRunner runner = Substitute.For<IProcessRunner>();
    private readonly IExecutableLocator locator = Substitute.For<IExecutableLocator>();

    private ReportCoordinator Coordinator(ListLogger<ReportCoordinator> logger, IFileSystem? system = null) => new(
        system ?? fs,
        index,
        Substitute.For<IExcludedSessions>(),
        TestAiCalls.Gate(runner),
        locator,
        new ReportActivityTracker(),
        Substitute.For<IEvolveSessionCleanup>(),
        Substitute.For<ICopilotReportDigestBuilder>(),
        Microsoft.Extensions.Options.Options.Create(new SessionInsightsOptions { DataRoot = DataRoot, ReportTimeout = TimeSpan.FromMinutes(10) }),
        TimeProvider.System,
        logger);

    private Session GivenClaudeSession()
    {
        fs.AddDirectory(Cwd);
        locator.Locate(Arg.Any<string>()).Returns(@"C:\bin\claude.exe");
        var session = new Session { Id = NewId(), Source = SessionSource.Claude, Cwd = Cwd, Title = "Title", Recap = "Recap" };
        index.FindAsync(session.Id, Arg.Any<CancellationToken>()).Returns(new ValueTask<Session?>(session));
        return session;
    }

    [Fact]
    public async Task Execute_UnexpectedIoFailure_LogsTypeOnly()
    {
        var session = GivenClaudeSession();
        runner.RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>())
            .Returns<Task<ProcessResult>>(_ => throw new IOException($@"Could not read C:\Users\{Sentinel}\data\file"));
        var logger = new ListLogger<ReportCoordinator>();
        var coordinator = Coordinator(logger);
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);

        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        var entry = logger.Entries.Where(e => e.Level == LogLevel.Error).ShouldHaveSingleItem();
        entry.Exception.ShouldBeNull(); // an exception object would put the file path and user name in the log
        entry.Properties["ExceptionType"].ShouldBe(nameof(IOException));
        logger.AllText().ShouldNotContain(text => text.Contains(Sentinel, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Execute_ResolvedCli_LogsFileNameOnly()
    {
        var session = GivenClaudeSession();
        locator.Locate(Arg.Any<string>()).Returns($@"C:\Users\{Sentinel}\AppData\bin\claude.exe");
        runner.RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>())
            .Returns(new ProcessResult(0, """{"result":"# Report","session_id":"00000000-0000-0000-0000-000000000001","is_error":false}""", string.Empty));
        var logger = new ListLogger<ReportCoordinator>();
        var coordinator = Coordinator(logger);
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);

        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        // The sinks print only the rendered message, so the file name has to be in it.
        var entry = logger.Entries.Where(e => e.Template.Contains("resolved to", StringComparison.Ordinal)).ShouldHaveSingleItem();
        entry.Message.ShouldContain("claude.exe");
        logger.AllText().ShouldNotContain(text => text.Contains(Sentinel, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Execute_SuccessfulRun_LogsNoError()
    {
        var session = GivenClaudeSession();
        runner.RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>())
            .Returns(new ProcessResult(0, """{"result":"# Report","session_id":"00000000-0000-0000-0000-000000000001","is_error":false}""", string.Empty));
        var logger = new ListLogger<ReportCoordinator>();
        var coordinator = Coordinator(logger);
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);

        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        logger.Entries.ShouldNotContain(e => e.Level >= LogLevel.Warning);
    }

    [Fact]
    public void Load_UnreadableRunFile_LogsTypeAndFileNameOnly()
    {
        var file = fs.Path.Combine(DataRoot, "reports", NewId(), "v1.json");
        fs.AddFile(file, new MockFileData("{}"));
        fs.GetFile(file).AllowedFileShare = FileShare.None;
        var logger = new ListLogger<ReportCoordinator>();

        _ = Coordinator(logger);

        var entry = logger.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Warning);
        entry.Exception.ShouldBeNull(); // an exception object would put the file path and user name in the log
        entry.Properties["ExceptionType"].ShouldBe(nameof(IOException));
        entry.Properties["FileName"].ShouldBe("v1.json");
        logger.AllText().ShouldNotContain(text => text.Contains(Sentinel, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(typeof(IOException), 2)]
    [InlineData(typeof(UnauthorizedAccessException), 2)]
    [InlineData(typeof(IOException), 3)]
    [InlineData(typeof(UnauthorizedAccessException), 3)]
    public async Task Execute_StatusCannotBeSaved_LogsOneWarningWithTypeAndCodeOnly(Type failureType, int refusedWrite)
    {
        var session = GivenClaudeSession();
        runner.RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>())
            .Returns(new ProcessResult(0, """{"result":"# Report","session_id":"00000000-0000-0000-0000-000000000001","is_error":false}""", string.Empty));
        var files = new RefusingFiles(fs, failureType) { RefusesWrite = write => write == refusedWrite };
        var logger = new ListLogger<ReportCoordinator>();
        var coordinator = Coordinator(logger, files.System);
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);

        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        ShouldHoldOneSaveWarning(logger, files.Failure);
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task Load_StatusCannotBeSaved_LogsOneWarningWithTypeAndCodeOnly(Type failureType)
    {
        var session = GivenClaudeSession();
        await Coordinator(new ListLogger<ReportCoordinator>()).StartAsync(session.Id, TestContext.Current.CancellationToken);
        var files = new RefusingFiles(fs, failureType) { RefusesWrite = _ => true };
        var logger = new ListLogger<ReportCoordinator>();

        _ = Coordinator(logger, files.System);

        ShouldHoldOneSaveWarning(logger, files.Failure);
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public void Load_RunFileCannotBeRead_LogsOneWarningWithTypeAndCodeOnly(Type failureType)
    {
        fs.AddFile(fs.Path.Combine(DataRoot, "reports", NewId(), "v1.json"), new MockFileData("{}"));
        var files = new RefusingFiles(fs, failureType) { RefusesRead = _ => true };
        var logger = new ListLogger<ReportCoordinator>();

        _ = Coordinator(logger, files.System);

        var entry = logger.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Warning);
        entry.Exception.ShouldBeNull();
        entry.Properties["ExceptionType"].ShouldBe(failureType.Name);
        entry.Properties["HResult"].ShouldBe(files.Failure.HResult);
        logger.AllText().ShouldNotContain(text => text.Contains(Sentinel, StringComparison.Ordinal));
    }

    private static void ShouldHoldOneSaveWarning(ListLogger<ReportCoordinator> logger, Exception failure)
    {
        var entry = logger.Entries.Where(e => e.Level >= LogLevel.Warning).ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Warning);
        entry.Exception.ShouldBeNull(); // an exception object would put the file path and user name in the log
        entry.Properties["ExceptionType"].ShouldBe(failure.GetType().Name);
        entry.Properties["HResult"].ShouldBe(failure.HResult);
        logger.AllText().ShouldNotContain(text => text.Contains(Sentinel, StringComparison.Ordinal));
    }

    [Fact]
    public void Load_ReadableRunFiles_LogsNothing()
    {
        fs.AddDirectory(fs.Path.Combine(DataRoot, "reports"));
        var logger = new ListLogger<ReportCoordinator>();

        _ = Coordinator(logger);

        logger.Entries.ShouldBeEmpty();
    }

    private static string ReportFolder => ReportActivityTracker.WorkingDirectory;

    private async Task<ListLogger<ReportCoordinator>> RunRefusedCopilotAsync(IFileSystem? system = null)
    {
        var session = new Session { Id = NewId(), Source = SessionSource.Copilot, Cwd = Cwd, Title = "Title", Recap = "Recap" };
        index.FindAsync(session.Id, Arg.Any<CancellationToken>()).Returns(new ValueTask<Session?>(session));
        locator.Locate(Arg.Any<string>()).Returns(@"C:\bin\copilot.exe");
        var logger = new ListLogger<ReportCoordinator>();
        var coordinator = new ReportCoordinator(
            system ?? fs,
            index,
            Substitute.For<IExcludedSessions>(),
            TestAiCalls.Gate(runner),
            locator,
            new ReportActivityTracker(),
            Substitute.For<IEvolveSessionCleanup>(),
            Substitute.For<ICopilotReportDigestBuilder>(),
            Microsoft.Extensions.Options.Options.Create(new SessionInsightsOptions { DataRoot = DataRoot, ReportTimeout = TimeSpan.FromMinutes(10) }),
            TimeProvider.System,
            logger);
        var run = await coordinator.StartAsync(session.Id, TestContext.Current.CancellationToken);

        await coordinator.ExecuteAsync(run.Id, TestContext.Current.CancellationToken);

        return logger;
    }

    // The folder check's own warning must also hold no folder name. The whole log of the run must hold no path, the
    // "Report run failed" warning included: it carries the refusal text, which names the folder (not its path) on purpose (#691).
    private static void ShouldHoldNoFolderPath(ListLogger<ReportCoordinator> logger)
    {
        logger.AllText().ShouldNotContain(text =>
            text.Contains(ReportFolder, StringComparison.OrdinalIgnoreCase)
            || text.Contains(Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)
            || text.Contains(Sentinel, StringComparison.Ordinal));
        var refusal = logger.Entries.Where(e => e.Level == LogLevel.Warning && e.Template.StartsWith("Report working folder", StringComparison.Ordinal)).ShouldHaveSingleItem();
        refusal.Exception.ShouldBeNull();
        new[] { refusal.Template, refusal.Message }.Concat(refusal.Properties.Values.Select(value => value?.ToString() ?? string.Empty)).ShouldNotContain(text =>
            text.Contains(ReportFolder, StringComparison.OrdinalIgnoreCase)
            || text.Contains(Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)
            || text.Contains("ai-session-stats-report", StringComparison.OrdinalIgnoreCase)
            || text.Contains(Sentinel, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Execute_ReportFolderIsALink_LogsNoFolderPath()
    {
        fs.AddDirectory(ReportFolder);
        fs.File.SetAttributes(ReportFolder, FileAttributes.Directory | FileAttributes.ReparsePoint);

        var logger = await RunRefusedCopilotAsync();

        ShouldHoldNoFolderPath(logger);
    }

    [Fact]
    public async Task Execute_ReportFolderIsNotEmpty_LogsEntryCountAndNoFolderPath()
    {
        fs.AddFile(fs.Path.Combine(ReportFolder, "leftover.txt"), new MockFileData("x"));

        var logger = await RunRefusedCopilotAsync();

        ShouldHoldNoFolderPath(logger);
        logger.Entries.ShouldContain(e => Equals(e.Properties.GetValueOrDefault("EntryCount"), 1));
    }

    [Fact]
    public async Task Execute_ReportFolderCannotBeListed_LogsTypeAndNoFolderPath()
    {
        var failure = new IOException($@"denied for C:\Users\{Sentinel}\secret");
        var directory = Substitute.For<IDirectory>();
        directory.CreateDirectory(Arg.Any<string>()).Returns(call => fs.Directory.CreateDirectory(call.Arg<string>()));
        directory.EnumerateFileSystemEntries(Arg.Any<string>()).Throws(failure);
        var system = Substitute.For<IFileSystem>();
        system.Path.Returns(fs.Path);
        system.File.Returns(fs.File);
        system.FileInfo.Returns(fs.FileInfo);
        system.DirectoryInfo.Returns(fs.DirectoryInfo);
        system.Directory.Returns(directory);

        var logger = await RunRefusedCopilotAsync(system);

        ShouldHoldNoFolderPath(logger);
        logger.Entries.ShouldContain(e => Equals(e.Properties.GetValueOrDefault("ExceptionType"), nameof(IOException)));
    }
}
