using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Insights;
using SessionInsights.Infrastructure.Sessions;
using SessionInsights.Infrastructure.Tests.Consent;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

/// <summary>The pass that stores the per-prompt records (#254). Made-up data only.</summary>
public sealed class PromptRecordPassTests
{
    private const string December = @"prompts\2026-12.jsonl";

    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly PromptStoreFixture f = new();
    private readonly ISessionIndex index = Substitute.For<ISessionIndex>();
    private readonly List<Session> sessions = [];
    private readonly FakeExcluded excluded = new();
    private readonly FakeReader claude = new(SessionSource.Claude);
    private readonly FakeReader copilot = new(SessionSource.Copilot);
    private readonly ListLogger<PromptRecordPass> logger = new();
    private readonly PromptRecordPass pass;

    public PromptRecordPassTests()
    {
        index.GetAllAsync(Arg.Any<CancellationToken>()).Returns(_ => new ValueTask<IReadOnlyList<Session>>([.. sessions]));
        pass = new PromptRecordPass(f.Store, index, excluded, [claude, copilot], f.Fs, f.Answers, f.Clock, logger);
    }

    private static DateTimeOffset December1(int minute = 0) => new(2026, 12, 1, 10, minute, 0, TimeSpan.Zero);

    private static SessionPrompt Prompt(string? id, int index = 0, long? context = 10, bool fallback = false, DateTimeOffset? at = null) =>
        new(id, index, at ?? December1(index), context, fallback, null, false);

    private static Session Make(string id, SessionSource source, params SessionPrompt[] prompts) => new()
    {
        Id = id,
        Source = source,
        Title = "sentinel-title",
        Cwd = @"C:\sentinel-folder\project",
        StartedAt = December1(),
        Prompts = prompts,
    };

    private Session Add(Session session, TimeSpan? writtenAgo = null)
    {
        sessions.RemoveAll(s => s.Id == session.Id);
        sessions.Add(session);
        var file = $@"D:\transcripts\{session.Id}.jsonl";
        f.Fs.AddFile(file, new MockFileData("x") { LastWriteTime = f.Clock.Now - (writtenAgo ?? TimeSpan.FromHours(1)) });
        var reader = session.Source == SessionSource.Claude ? claude : copilot;
        reader.Groups[session.Id] = new SessionFileGroup(session.Id, "signature", [file]);
        return session;
    }

    private Task Run() => pass.RunAsync(Ct);

    private IReadOnlyList<PromptRecord> Rows() => f.Store.ExportAsync(Ct).GetAwaiter().GetResult().Rows;

    [Fact]
    public async Task Run_SessionsOfBothCLIs_StoresOneRowForEachPromptWithAnIdAndATime()
    {
        Add(Make("s1", SessionSource.Claude, Prompt("p1", 0, 125, fallback: true), Prompt(null, 1), Prompt("p3", 2, null), Prompt("p1", 3, 999)));
        Add(Make("s2", SessionSource.Copilot, new SessionPrompt("e1", 0, null, 5, false, null, false), Prompt("e2", 1, 7)));

        await Run();

        Rows().Select(r => (r.Source, r.SessionId, r.PromptId, r.PromptIndex, r.ContextTokens, r.PermissionWaits, r.Day))
            .ShouldBe(
                [
                    ("claude", "s1", "p1", 0, 125L, null, new DateOnly(2026, 12, 1)),
                    ("claude", "s1", "p3", 2, null, null, new DateOnly(2026, 12, 1)),
                    ("copilot", "s2", "e2", 1, 7L, null, new DateOnly(2026, 12, 1)),
                ],
                ignoreOrder: true);
        logger.Entries.ShouldContain(e => e.Message.Contains("1 prompts with a context size from the fallback", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Run_NothingChanged_ChangesNoByte()
    {
        Add(Make("s1", SessionSource.Claude, Prompt("p1")));
        await Run();
        var before = f.Text(December);
        var writtenAt = f.Fs.File.GetLastWriteTimeUtc(f.At(December));

        await Run();

        f.Text(December).ShouldBe(before);
        f.Fs.File.GetLastWriteTimeUtc(f.At(December)).ShouldBe(writtenAt);
    }

    [Fact]
    public async Task Run_APromptThatGotItsContextLater_CorrectsTheRow()
    {
        Add(Make("s1", SessionSource.Claude, Prompt("p1", context: null)));
        await Run();

        Add(Make("s1", SessionSource.Claude, Prompt("p1", context: 42)));
        await Run();

        Rows().Single().ContextTokens.ShouldBe(42);
    }

    [Fact]
    public async Task Run_PermissionWaits_AreStoredAndCorrectARowWithNone()
    {
        Add(Make("s1", SessionSource.Copilot, Prompt("e1")));
        Add(Make("s2", SessionSource.Claude, Prompt("p1")));
        await Run();

        Add(Make("s1", SessionSource.Copilot, Prompt("e1") with { PermissionWaits = 2 }));
        await Run();

        Rows().Select(r => (r.SessionId, r.PermissionWaits)).ShouldBe([("s1", 2), ("s2", null)], ignoreOrder: true);
    }

    [Fact]
    public async Task Run_ASessionWithASkippedLine_KeepsItsRowsUntilACleanRead()
    {
        Add(Make("s1", SessionSource.Claude, Prompt("p1", context: 10)));
        await Run();
        var broken = new Session
        {
            Id = "s1", Source = SessionSource.Claude, StartedAt = December1(), HasSkippedLines = true, Prompts = [Prompt("p1", context: null)],
        };
        Add(broken);

        await Run();

        Rows().Single().ContextTokens.ShouldBe(10);
        Add(Make("s1", SessionSource.Claude, Prompt("p1", context: 11)));
        await Run();
        Rows().Single().ContextTokens.ShouldBe(11);
    }

    [Fact]
    public async Task Run_ASessionWrittenInsideTheActiveWindow_IsStoredOnceItIsOutsideIt()
    {
        Add(Make("s1", SessionSource.Claude, Prompt("p1")), writtenAgo: TimeSpan.FromMinutes(1));

        await Run();

        f.Has(December).ShouldBeFalse();
        f.Clock.Now += TimeSpan.FromMinutes(10);
        await Run();
        Rows().Count.ShouldBe(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Run_WhenTheGateIsClosed_ReadsNoSession(bool folderFlag)
    {
        if (folderFlag)
        {
            f.Folders.Reading = OwnSessionsFixture.Raised(OwnSessionsFixture.ClaudeOtherOwner());
        }
        else
        {
            f.Gate.Given.Clear();
        }

        Add(Make("s1", SessionSource.Claude, Prompt("p1")));

        await Run();

        await index.DidNotReceiveWithAnyArgs().GetAllAsync(Arg.Any<CancellationToken>());
        f.Has(December).ShouldBeFalse();
    }

    [Fact]
    public async Task Run_ConsentGivenLater_StoresWhatWasThereBefore()
    {
        f.Gate.Given.Clear();
        Add(Make("s1", SessionSource.Claude, Prompt("p1")));
        await Run();

        f.Gate.Given.Add(InsightsConsentKinds.PromptRecords);
        await Run();

        Rows().Count.ShouldBe(1);
    }

    [Fact]
    public async Task Run_WithdrawnAndGivenAgainBetweenTwoPasses_WritesAgain()
    {
        Add(Make("s1", SessionSource.Claude, Prompt("p1")));
        await Run();
        f.Fs.File.Delete(f.At(December));

        f.Answers.Publish(InsightsConsentKinds.PromptRecords, ConsentAction.Withdraw);
        f.Answers.Publish(InsightsConsentKinds.PromptRecords, ConsentAction.Give);
        await Run();

        Rows().Count.ShouldBe(1);
    }

    [Fact]
    public async Task Run_WhileADeleteIsPending_WritesNothingAndTriesAgain()
    {
        const string marker = "prompts.delete-pending";
        f.Add(marker, "{\"clearedAt\":");
        Add(Make("s1", SessionSource.Claude, Prompt("p1")));

        await Run();

        f.Has(December).ShouldBeFalse();
        f.Fs.File.Delete(f.At(marker));
        await Run();
        Rows().Count.ShouldBe(1);
    }

    [Fact]
    public async Task Run_ExcludedSessionsAndSessionsFromBeforeADelete_AreNotStored()
    {
        Add(Make("s1", SessionSource.Claude, Prompt("p1")));
        Add(Make("s2", SessionSource.Claude, Prompt("p2")));
        excluded.Keys.Add(new SessionKeyRef("claude", "S2"));
        await Run();
        Rows().Select(r => r.SessionId).ShouldBe(["s1"]);

        await f.Store.DeleteAsync(Ct);
        Add(Make("s1", SessionSource.Claude, Prompt("p1")));
        await Run();

        Rows().ShouldBeEmpty();
    }

    [Fact]
    public async Task Run_WhenTheExcludedListCannotBeRead_WritesNothing()
    {
        Add(Make("s1", SessionSource.Claude, Prompt("p1")));
        excluded.Fails = true;

        await Should.ThrowAsync<ExcludedSessionsUnreadableException>(Run);

        f.Has(December).ShouldBeFalse();
    }

    [Fact]
    public async Task Run_StoredBytesAndLogs_HoldNoTitleFolderOrPromptId()
    {
        Add(Make("s1", SessionSource.Claude, Prompt("p1")));

        await Run();

        var stored = string.Concat(f.Fs.AllFiles.Where(p => p.StartsWith(PromptStoreFixture.Root, StringComparison.OrdinalIgnoreCase))
            .Select(p => Encoding.UTF8.GetString(f.Fs.File.ReadAllBytes(p))));
        stored.ShouldNotContain("sentinel");
        var logged = string.Join('\n', logger.AllText());
        logged.ShouldNotContain("sentinel");
        logged.ShouldNotContain("s1");
        logged.ShouldNotContain("p1");
    }

    [Fact]
    public void AddInfrastructure_RegistersThePassAndItsWriter()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOptions<SessionInsightsOptions>().Configure(o => o.DataRoot = PromptStoreFixture.Root);
        services.AddSingleton<IFileSystem>(new MockFileSystem(new Dictionary<string, MockFileData>(), @"C:\work"));
        services.AddInfrastructure();

        services.ShouldContain(d => d.ServiceType == typeof(PromptRecordPass));
        services.ShouldContain(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(PromptRecordWriter));
    }

    [Fact]
    public async Task Writer_NotReady_RunsNoPass_ThenRunsWhenReady()
    {
        var listed = Signal();
        index.GetAllAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            listed.TrySetResult();
            return new ValueTask<IReadOnlyList<Session>>([]);
        });
        var readiness = new ApplicationReadiness();
        using var writer = Writer(readiness);

        await writer.StartAsync(Ct);
        // A wait that is too short can only let a pass before readiness go unseen, never fail a correct writer.
        await Task.Delay(200, TestContext.Current.CancellationToken);
        listed.Task.IsCompleted.ShouldBeFalse();

        readiness.MarkReady();
        await listed.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        await writer.StopAsync(Ct);
    }

    [Fact]
    public async Task Writer_AfterAFailedPass_RunsTheNextAndLogsTheTypeOnly()
    {
        Add(Make("s1", SessionSource.Claude, Prompt("p1")));
        var third = Signal();
        var calls = 0;
        index.GetAllAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            switch (Interlocked.Increment(ref calls))
            {
                case 1:
                    throw new InvalidOperationException(@"C:\sentinel-folder");
                case 3:
                    third.TrySetResult();
                    break;
            }

            return new ValueTask<IReadOnlyList<Session>>([.. sessions]);
        });
        var readiness = new ApplicationReadiness();
        readiness.MarkReady();
        var writerLogger = new ListLogger<PromptRecordWriter>();
        using var writer = Writer(readiness, writerLogger);

        await writer.StartAsync(Ct);
        // The third pass starts after the second one ended.
        await third.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        await writer.StopAsync(Ct);

        Rows().Single().SessionId.ShouldBe("s1");
        var entry = writerLogger.Entries.Single();
        entry.Message.ShouldContain(nameof(InvalidOperationException));
        entry.Message.ShouldNotContain("sentinel");
        entry.Exception.ShouldBeNull();
        writer.ExecuteTask.ShouldNotBeNull().IsCompletedSuccessfully.ShouldBeTrue();
    }

    [Fact]
    public async Task Writer_StoppedBeforeReady_StopsCleanlyWithoutAPass()
    {
        using var writer = Writer(new ApplicationReadiness());

        await writer.StartAsync(Ct);
        await writer.StopAsync(Ct);

        // Completed, or cancelled before it started to run; never faulted.
        var run = writer.ExecuteTask.ShouldNotBeNull();
        run.IsCompleted.ShouldBeTrue();
        run.IsFaulted.ShouldBeFalse();
        await index.DidNotReceiveWithAnyArgs().GetAllAsync(Arg.Any<CancellationToken>());
    }

    private PromptRecordWriter Writer(ApplicationReadiness readiness, ListLogger<PromptRecordWriter>? writerLogger = null) =>
        new(pass, readiness, new NoWaitClock(), writerLogger ?? new ListLogger<PromptRecordWriter>());

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Lets every wait between two passes end at once.</summary>
    private sealed class NoWaitClock : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            System.CreateTimer(callback, state, TimeSpan.Zero, period);
    }

    internal sealed class FakeExcluded : IExcludedSessionList
    {
        public List<SessionKeyRef> Keys { get; } = [];

        public bool Fails { get; set; }

        public ValueTask<IReadOnlyList<SessionKeyRef>> GetExcludedAsync(CancellationToken cancellationToken) =>
            Fails ? throw new ExcludedSessionsUnreadableException() : new([.. Keys]);
    }

    internal sealed class FakeReader(SessionSource source) : ISessionSourceReader
    {
        public Dictionary<string, SessionFileGroup> Groups { get; } = [];

        public Exception? Throws { get; set; }

        public SessionSource Source => source;

        public IReadOnlyList<SessionFileGroup> Discover() => Throws is null ? [.. Groups.Values] : throw Throws;

        public Session? Parse(SessionFileGroup group, DateTimeOffset now) => throw new NotSupportedException();

        public ParseResult? ParseWithContributions(SessionFileGroup group, DateTimeOffset now, ParseOptions options) => throw new NotSupportedException();
    }
}
