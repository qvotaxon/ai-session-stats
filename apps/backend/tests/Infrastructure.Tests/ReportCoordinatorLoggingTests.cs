using System;
using System.IO;
using System.Linq;
using System.IO.Abstractions.TestingHelpers;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NSubstitute;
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

    private ReportCoordinator Coordinator(ListLogger<ReportCoordinator> logger) => new(
        fs,
        index,
        Substitute.For<IExcludedSessions>(),
        runner,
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

    [Fact]
    public void Load_ReadableRunFiles_LogsNothing()
    {
        fs.AddDirectory(fs.Path.Combine(DataRoot, "reports"));
        var logger = new ListLogger<ReportCoordinator>();

        _ = Coordinator(logger);

        logger.Entries.ShouldBeEmpty();
    }
}
