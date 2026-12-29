using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SessionInsights.Application.Common;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Insights;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

/// <summary>The withdrawal in a running app and the order of the start (#627, T19 to T22).</summary>
public sealed class InsightsWithdrawalStartupTests
{
    private const string Kind = InsightsConsentKinds.PromptRecords;
    private const string SaltPath = @"insights\insights-salt.json";
    private const string OldMonth = @"prompts\2025-01.jsonl";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Withdraw_InARunningApp_DeletesWithoutARestart()
    {
        var f = new InsightsWithdrawalFixture();
        await f.StartWithOneRowAsync();
        f.Has(WithdrawalFixture.December).ShouldBeTrue();
        f.Has(SaltPath).ShouldBeTrue();

        await f.WithdrawAsync(f.Service);
        await f.Startup.StopAsync(Ct);

        f.C.Fs.Directory.Exists(f.C.Fs.Path.Combine(f.C.Root, "prompts")).ShouldBeFalse();
        f.Has(WithdrawalFixture.Done).ShouldBeTrue();
        f.Has(SaltPath).ShouldBeFalse();
    }

    [Fact]
    public async Task Delete_AfterARestartRenamedTheRecordAside_RecordsTheTime()
    {
        var f = new InsightsWithdrawalFixture();
        await f.Startup.StartAsync(Ct);
        await f.GiveAsync(f.Service);
        await f.Startup.StopAsync(Ct);
        f.C.Fs.Directory.Exists(f.C.Fs.Path.Combine(f.C.Root, "prompts")).ShouldBeFalse();

        // A restart with a damaged record renames it aside.
        f.C.Fs.File.WriteAllText(f.C.Fs.Path.Combine(f.C.Root, "consents.json"), "cut off");
        await f.Service.StartAsync(Ct);
        var aside = f.C.Fs.Directory.GetFiles(f.C.Root, "consents.unreadable-*.json").ShouldHaveSingleItem();
        f.Has("consents.json").ShouldBeFalse();
        await f.Startup.StartAsync(Ct);

        await f.Store.DeleteAsync(Ct);

        f.Text(WithdrawalFixture.Cleared).ShouldContain("clearedAt");
        f.Has("consents.json").ShouldBeFalse();
        f.C.Fs.File.ReadAllText(aside).ShouldBe("cut off");

        await f.GiveAsync(f.Service);
        await f.Startup.Pending;
        var reader = new StandInReader("2026-12-18", "2026-12-22");
        (await f.Store.BackfillAsync(reader, Ct)).ShouldBe(InsightsWriteResult.Written);
        reader.Read_.ShouldBe(["2026-12-22"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithdrawAndGive_HandledInEitherOrder_RemovesTheOldRowsAndKeepsTheSalt(bool giveFirst)
    {
        var f = new InsightsWithdrawalFixture();
        await f.StartWithOneRowAsync();
        var salt = f.Text(SaltPath);
        await f.WithdrawAsync(f.Silent);
        await f.GiveAsync(f.Silent);

        ConsentAction[] order = giveFirst ? [ConsentAction.Give, ConsentAction.Withdraw] : [ConsentAction.Withdraw, ConsentAction.Give];
        foreach (var action in order)
        {
            f.Answers.Publish(Kind, action);
        }

        await f.Startup.StopAsync(Ct);

        f.Has(WithdrawalFixture.December).ShouldBeFalse();
        f.Has(WithdrawalFixture.Done).ShouldBeTrue();
        f.Text(SaltPath).ShouldBe(salt);
    }

    [Fact]
    public async Task Stop_AfterOneQueuedWorkFailed_WaitsForBothAndRunsTheNext()
    {
        var f = new InsightsWithdrawalFixture();
        await f.StartWithOneRowAsync();
        using var release = new ManualResetEventSlim();
        var deletes = 0;
        f.File.BeforeDelete = path =>
        {
            if (path.EndsWith("2026-12.jsonl", StringComparison.OrdinalIgnoreCase) && Interlocked.Increment(ref deletes) == 1)
            {
                release.Wait(TimeSpan.FromSeconds(30));
                throw new InvalidOperationException("made up");
            }
        };

        await f.WithdrawAsync(f.Service);
        await f.GiveAsync(f.Service);
        var stop = f.Startup.StopAsync(Ct);
        stop.IsCompleted.ShouldBeFalse();
        release.Set();
        await stop;

        f.Has(WithdrawalFixture.December).ShouldBeFalse();
        f.Has(WithdrawalFixture.Done).ShouldBeTrue();
        f.Logger.Entries.ShouldContain(e => e.Message.Contains(nameof(InvalidOperationException), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Start_CompletesAWithdrawalBeforeTheSaltRuleOfThePurge()
    {
        var w = new WithdrawalFixture();
        await w.GiveAndStoreAsync();
        w.F.Add(SaltPath, """{"salt":"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=","saltId":"made-up","schemaVersion":1}""");
        w.Answer(ConsentAction.Withdraw, 2);
        var steps = new List<string>();
        w.File.BeforeMove = (_, to) => Note(to);
        w.File.BeforeDelete = Note;

        await Startup(w.F).StartAsync(Ct);

        w.ShouldHoldNothingOfTheKind();
        w.F.Has(SaltPath).ShouldBeFalse();
        steps.IndexOf(WithdrawalFixture.Done).ShouldBeGreaterThanOrEqualTo(0);
        steps.IndexOf("insights-salt.json").ShouldBeGreaterThan(steps.IndexOf(WithdrawalFixture.Done));

        void Note(string path) => steps.Add(path[(path.LastIndexOf('\\') + 1)..]);
    }

    [Fact]
    public async Task Start_WithAWithdrawalThatCannotComplete_StillPurges()
    {
        var w = new WithdrawalFixture();
        await w.GiveAndStoreAsync();
        w.Answer(ConsentAction.Withdraw, 2);
        w.Answer(ConsentAction.Give, 3);
        w.F.Add(OldMonth, PromptStoreFixture.Row("expired", "2025-01-01") + "\n");
        w.F.Add(WithdrawalFixture.Marker, WithdrawalFixture.Watermark(WithdrawalFixture.Time(4)));
        w.InUse(WithdrawalFixture.Marker);

        await Startup(w.F).StartAsync(Ct);

        w.F.Has(OldMonth).ShouldBeFalse();
        w.F.Has(WithdrawalFixture.December).ShouldBeTrue();
        w.F.Has(WithdrawalFixture.Done).ShouldBeFalse();
    }

    [Fact]
    public async Task Start_WhenItsFirstWorkThrows_LogsTheTypeAndStillPurges()
    {
        var w = new WithdrawalFixture();
        await w.GiveAndStoreAsync();
        w.F.Add(OldMonth, PromptStoreFixture.Row("expired", "2025-01-01") + "\n");
        w.F.Add(WithdrawalFixture.Marker, WithdrawalFixture.Watermark(WithdrawalFixture.Time(2)));
        var thrown = 0;
        w.File.BeforeReadAllText = path =>
        {
            if (path.EndsWith(WithdrawalFixture.Marker, StringComparison.OrdinalIgnoreCase) && thrown++ == 0)
            {
                throw new NotSupportedException("made up");
            }
        };
        var logger = new ListLogger<InsightsStartup>();

        await new InsightsStartup(w.F.Store, w.F.Answers, logger).StartAsync(Ct);

        w.F.Has(OldMonth).ShouldBeFalse();
        logger.Entries.ShouldContain(e => e.Message.Contains(nameof(NotSupportedException), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Start_GivenKindWithAMarker_ReplaysItBeforeThePurge()
    {
        var w = new WithdrawalFixture();
        await w.GiveAndStoreAsync();
        w.F.Add(OldMonth, PromptStoreFixture.Row("expired", "2025-01-01") + "\n");
        w.F.Add(WithdrawalFixture.Marker, WithdrawalFixture.Watermark(WithdrawalFixture.Time(2)));
        var steps = new List<string>();
        w.File.BeforeMove = (_, to) => Note(to);
        w.File.BeforeDelete = Note;

        await Startup(w.F).StartAsync(Ct);

        w.F.Has(WithdrawalFixture.Marker).ShouldBeFalse();
        w.F.Has(OldMonth).ShouldBeFalse();

        // The replay writes the watermark file first, so the old month goes by the delete and not by the purge.
        steps.IndexOf("cleared.json").ShouldBeGreaterThanOrEqualTo(0);
        steps.IndexOf("2025-01.jsonl").ShouldBeGreaterThan(steps.IndexOf("cleared.json"));

        void Note(string path) => steps.Add(path[(path.LastIndexOf('\\') + 1)..]);
    }

    [Fact]
    public async Task Start_WaitsForThePurge()
    {
        var fs = new MockFileSystem(new Dictionary<string, MockFileData>(), @"C:\work");
        var old = fs.Path.Combine(PromptStoreFixture.Root, OldMonth);
        fs.AddFile(old, new MockFileData(PromptStoreFixture.Row("expired", "2020-01-01") + "\n"));
        await using var provider = Services(fs).BuildServiceProvider();
        var release = new TaskCompletionSource();
        var held = provider.GetRequiredService<InsightsLocks>().Prompts.RunAsync(
            async () =>
            {
                await release.Task;
                return true;
            },
            Ct);

        var start = ActivatorUtilities.CreateInstance<InsightsStartup>(provider).StartAsync(Ct);

        // A bounded wait: a start that does not wait for the purge would be done long before it ends.
        var first = await Task.WhenAny(start, Task.Delay(TimeSpan.FromSeconds(1), Ct));
        var stillThere = fs.File.Exists(old);
        release.SetResult();
        await held;
        await start;
        first.ShouldNotBe(start);
        stillThere.ShouldBeTrue();
        fs.File.Exists(old).ShouldBeFalse();
    }

    [Fact]
    public void Container_StartsTheStoreBeforeTheBackfill()
    {
        var services = Services(new MockFileSystem(new Dictionary<string, MockFileData>(), @"C:\work"));

        var hosted = services.Where(d => d.ServiceType == typeof(IHostedService)).Select(d => d.ImplementationType).ToList();

        hosted.IndexOf(typeof(InsightsStartup)).ShouldBeGreaterThanOrEqualTo(0);
        hosted.IndexOf(typeof(PromptRecordWriter)).ShouldBeGreaterThan(hosted.IndexOf(typeof(InsightsStartup)));
    }

    [Fact]
    public async Task Container_GivesTheStoreTheOneSharedLocks()
    {
        var fs = new MockFileSystem(new Dictionary<string, MockFileData>(), @"C:\work");
        var salt = fs.Path.Combine(PromptStoreFixture.Root, "insights", "insights-salt.json");
        fs.AddFile(salt, new MockFileData("""{"salt":"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=","saltId":"made-up","schemaVersion":1}"""));
        await using var provider = Services(fs).BuildServiceProvider();
        var locks = provider.GetRequiredService<InsightsLocks>();
        var store = provider.GetRequiredService<PromptRecordStore>();
        var release = new TaskCompletionSource();

        // The lock of the ratings has no lock file, so only the shared instance can make the salt rule of the purge wait.
        var held = locks.Ratings.RunAsync(
            async () =>
            {
                await release.Task;
                return true;
            },
            Ct);

        var purge = store.PurgeAsync(Ct);

        // A bounded wait: a store with locks of its own would be done long before it ends.
        (await Task.WhenAny(purge, Task.Delay(TimeSpan.FromSeconds(1), Ct))).ShouldNotBe(purge);
        fs.File.Exists(salt).ShouldBeTrue();
        release.SetResult();
        await held;
        await purge;
        fs.File.Exists(salt).ShouldBeFalse();
    }

    private static ServiceCollection Services(IFileSystem fs)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOptions<SessionInsightsOptions>().Configure(o => o.DataRoot = PromptStoreFixture.Root);
        services.AddSingleton(fs);
        services.AddInfrastructure();
        return services;
    }

    private static InsightsStartup Startup(PromptStoreFixture f) => new(f.Store, f.Answers, new ListLogger<InsightsStartup>());
}
