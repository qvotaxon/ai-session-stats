using System;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.UsageHistory;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Snapshots;
using SessionInsights.Infrastructure.Tests.Snapshots;
using Shouldly;
using Xunit;
using Problem = SessionInsights.Infrastructure.Tests.Consent.ConsentRecordProblemTests;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>What still works, and what waits, while the consent record cannot be used or a withdrawal is not saved (issue #924).</summary>
public sealed class ConsentRecordProblemFlowTests
{
    private const string History = ConsentKinds.UsageHistory;
    private const string Names = ConsentKinds.AgentNames;
    private static CancellationToken Ct => CancellationToken.None;

    private sealed class NoFlags : IFolderFlagsReader
    {
        public FolderFlags Read() => new(false, false, false, false);
    }

    private static FolderConfirmationKey Key(ConsentFixture f) =>
        new(f.Fs, Options.Create(new SessionInsightsOptions { DataRoot = f.Root }), f.FileAccess);

    private static Task<ConsentViewDto> ViewAsync(ConsentFixture f) =>
        new GetUsageHistoryConsentQueryHandler(
                f.Service,
                new OwnSessionsStatusReader(new FakeOwnFolders(), f.Store, Key(f)),
                new UsageHistoryFiles(f.Store, f.Fs, new NoFlags()),
                f.Catalogue)
            .Handle(new GetUsageHistoryConsentQuery(), Ct)
            .AsTask();

    private static async Task<string[]> NoticeIdsAsync(ConsentFixture f) =>
        [.. (await ViewAsync(f)).OwnSessions.Notices.Select(notice => notice.Id)];

    private static async Task<ConsentStartupState> StartAsync(ConsentFixture f, TimeProvider clock)
    {
        var state = new ConsentStartupState();
        await new ConsentStartup(f.Service, state, new ListLogger<ConsentStartup>(), clock).StartAsync(Ct);
        return state;
    }

    private static async Task WithRowsAsync(ConsentFixture f)
    {
        await f.GiveHistoryAsync();
        await f.UpsertAsync(await f.SliceAsync());
    }

    [Theory]
    [InlineData(Problem.Locked)]
    [InlineData(Problem.Closed)]
    [InlineData(Problem.Newer)]
    public async Task Clear_RecordUnavailable_ClearsAndLeavesTheRecord(string how)
    {
        var f = new ConsentFixture();
        await WithRowsAsync(f);
        Problem.Break(f, how);
        var before = f.Fs.File.ReadAllBytes(f.ConsentsPath);

        (await f.NewClear().ClearAsync(Ct)).ShouldBe(ClearResult.Done);

        f.Fs.File.ReadAllBytes(f.ConsentsPath).ShouldBe(before);
        f.AsideFiles().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(Problem.Locked)]
    [InlineData(Problem.Closed)]
    [InlineData(Problem.Newer)]
    public async Task Start_RecordUnavailable_FinishesAPendingClearAndNothingElse(string how)
    {
        var f = new ConsentFixture();
        await WithRowsAsync(f);
        f.Rows.Hooked!.BeforeDelete = _ => throw new IOException("held");
        f.Rows.HookedDir!.BeforeDirectoryDelete = _ => throw new IOException("held");
        try
        {
            await f.NewClear().ClearAsync(Ct);
        }
        catch (IOException)
        {
            // The Clear is left unfinished, which is what this test starts from.
        }

        f.Rows.Hooked.BeforeDelete = null;
        f.Rows.HookedDir.BeforeDirectoryDelete = null;
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeTrue();
        Problem.Break(f, how);
        var before = f.Fs.File.ReadAllBytes(f.ConsentsPath);

        var state = await StartAsync(f, f.Clock);

        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeFalse();
        state.Finished.ShouldBeFalse();
        f.Fs.File.ReadAllBytes(f.ConsentsPath).ShouldBe(before);
    }

    [Fact]
    public async Task LateStart_RecordReadableAgain_FinishedAtMostOnceAMinute()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        var clock = new SettableClock(PassHarness.Start);
        var release = Problem.Break(f, Problem.Locked);
        var state = await StartAsync(f, clock);
        release();

        clock.Advance(TimeSpan.FromSeconds(59));
        (await state.TryFinishAsync(clock.GetUtcNow(), Ct)).ShouldBeFalse();
        clock.Advance(TimeSpan.FromSeconds(1));
        (await state.TryFinishAsync(clock.GetUtcNow(), Ct)).ShouldBeTrue();
        state.Finished.ShouldBeTrue();
    }

    [Fact]
    public async Task LateStart_AnotherFailure_IsNotTriedAgain()
    {
        var state = new ConsentStartupState();
        var calls = 0;
        state.RetryLater(
            _ =>
            {
                calls++;
                throw new IOException("a file could not be changed");
            },
            PassHarness.Start);

        (await state.TryFinishAsync(PassHarness.Start.AddMinutes(2), Ct)).ShouldBeFalse();
        (await state.TryFinishAsync(PassHarness.Start.AddMinutes(4), Ct)).ShouldBeFalse();

        calls.ShouldBe(1);
    }

    [Fact]
    public async Task Pass_LateStartNotDone_StoresNothing()
    {
        var h = new PassHarness(startupFinished: false);
        await h.Fx.GiveHistoryAsync();
        h.AddClaude("s1");
        var release = Problem.Break(h.Fx, Problem.Locked);
        await new ConsentStartup(h.Fx.Service, h.Startup, new ListLogger<ConsentStartup>(), h.Clock).StartAsync(Ct);
        release();

        await h.RunAsync();
        h.Store.Upserts.ShouldBeEmpty();

        h.Clock.Advance(TimeSpan.FromMinutes(1));
        await h.RunAsync();
        h.Startup.Finished.ShouldBeTrue();
        h.Store.Upserts.ShouldNotBeEmpty();
    }

    [Theory]
    [InlineData(Problem.Locked, "record-cannot-open")]
    [InlineData(Problem.Closed, "record-cannot-open")]
    [InlineData(Problem.Newer, "record-newer")]
    public async Task View_RecordUnavailable_SaysWhyAsksNothingAndWritesNothing(string how, string notice)
    {
        var f = new ConsentFixture();
        await WithRowsAsync(f);
        var before = f.AllFiles();
        Problem.Break(f, how);

        var view = await ViewAsync(f);

        view.OwnSessions.Notices.Select(n => n.Id).ShouldContain(notice);
        view.OwnSessions.Notices.Select(n => n.Id).ShouldNotContain("record-lost");
        view.UsageHistory.Asks.ShouldBeFalse();
        view.AgentNames.Asks.ShouldBeFalse();
        f.AllFiles().ShouldBe(before);
    }

    [Fact]
    public async Task View_StartNotDone_SaysRestartIsNeeded()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        var service = new ConsentService(f.Store, f.Reader, f.Snapshots, f.Catalogue, f.Clock, startup: new ConsentStartupState());

        var view = await new GetUsageHistoryConsentQueryHandler(
                service,
                new OwnSessionsStatusReader(new FakeOwnFolders(), f.Store, Key(f)),
                new UsageHistoryFiles(f.Store, f.Fs, new NoFlags()),
                f.Catalogue)
            .Handle(new GetUsageHistoryConsentQuery(), Ct);

        view.OwnSessions.Notices.Select(n => n.Id).ShouldContain("restart-needed");
    }

    [Fact]
    public async Task Stop_WithdrawalCancelled_StaysUntilARestart()
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => f.Service.WithdrawAsync(History, cancelled.Token));

        f.Gate.IsGiven(History).ShouldBeFalse();
        f.Gate.IsGiven(Names).ShouldBeFalse();
        (await NoticeIdsAsync(f)).ShouldContain("withdrawal-not-saved");
        new ConsentFixture(f.Fs, f.Root, f.Files).Gate.IsGiven(History).ShouldBeTrue();
    }

    [Fact]
    public async Task Stop_HistoryNotSaved_ANamesGiveIsRefusedAndAHistoryGiveLeavesNamesStopped()
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        f.Files.Succeeds = false;
        await f.Service.WithdrawAsync(History, Ct);
        f.Files.Succeeds = true;

        (await f.Service.GiveAsync(Names, Ct)).ShouldBe(ConsentChangeResult.NamesNeedHistory);
        await f.GiveHistoryAsync();

        f.Gate.IsGiven(History).ShouldBeTrue();
        f.Gate.IsGiven(Names).ShouldBeFalse();
        (await NoticeIdsAsync(f)).ShouldContain("names-withdrawal-not-saved");
    }

    [Theory]
    [InlineData(History)]
    [InlineData(Names)]
    public async Task Stop_WithdrawalSavedLater_EndsIt(string kind)
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        f.Files.Succeeds = false;
        await f.Service.WithdrawAsync(kind, Ct);
        f.Files.Succeeds = true;

        (await f.Service.WithdrawAsync(kind, Ct)).ShouldBe(ConsentChangeResult.Done);

        f.Service.IsStopped(History).ShouldBeFalse();
        f.Service.IsStopped(Names).ShouldBeFalse();
        (await NoticeIdsAsync(f)).ShouldNotContain("withdrawal-not-saved");
    }

    [Fact]
    public async Task Clear_AfterAWithdrawalWithOnlyTheKeyLeft_SaysSoAndDeletesIt()
    {
        var f = new ConsentFixture();
        f.Seed(ConsentFixture.Kind(History, ConsentFixture.Answer("give", 1, 1), ConsentFixture.Answer("withdraw", 1, 2)));
        f.WriteRoot(FolderConfirmationKey.FileName, "made up");
        (await NoticeIdsAsync(f)).ShouldContain("deletion-unfinished");
        var clear = new UsageHistoryClear(f.Store, f.Reader, f.Snapshots, f.Clock, Key(f));

        (await clear.ClearAsync(Ct)).ShouldBe(ClearResult.Done);

        Key(f).Exists.ShouldBeFalse();
        (await NoticeIdsAsync(f)).ShouldNotContain("deletion-unfinished");
        (await clear.ClearAsync(Ct)).ShouldBe(ClearResult.NothingToClear);
    }

    [Theory]
    [InlineData("snapshots", "deletion-unknown")]
    [InlineData("snapshots/names", "deletion-unknown")]
    // The stored rows can still be listed, so they are known to be held.
    [InlineData("", "deletion-unfinished")]
    public async Task View_AfterAWithdrawalAFolderCannotBeListed_LoadsAndSaysWhatIsKnown(string folder, string notice)
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        await f.UpsertAsync(await f.SliceAsync());
        f.Seed(ConsentFixture.Kind(History, ConsentFixture.Answer("give", 1, 1), ConsentFixture.Answer("withdraw", 1, 2)));
        f.Fs.Directory.CreateDirectory(f.Fs.Path.Combine(f.Folder, "names"));
        var closed = folder.Length == 0 ? f.Root : f.Fs.Path.Combine([f.Root, .. folder.Split('/')]);
        f.Rows.HookedDir!.BeforeEnumerate = path =>
        {
            if (string.Equals(path, closed, StringComparison.OrdinalIgnoreCase))
            {
                throw new UnauthorizedAccessException("not for this account");
            }
        };

        var view = await ViewAsync(f);

        view.OwnSessions.Notices.Select(n => n.Id).ShouldContain(notice);
        view.UsageHistory.Asks.ShouldBeFalse();
        view.AgentNames.Asks.ShouldBeFalse();
    }

    [Fact]
    public async Task Stop_SetWhileAGiveIsSaving_OutlivesThatGive()
    {
        var f = new ConsentFixture();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        Task? withdrawal = null;
        f.Files.OnRestrict = _ =>
        {
            f.Files.OnRestrict = null;
            withdrawal = f.Service.WithdrawAsync(History, cancelled.Token);
        };

        await f.GiveHistoryAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => withdrawal!);

        f.Service.IsStopped(History).ShouldBeTrue();
        f.Gate.IsGiven(History).ShouldBeFalse();
    }

    [Fact]
    public async Task Stop_SetBeforeAGive_EndsWithThatGive()
    {
        var f = new ConsentFixture();
        f.Service.StopStoring(History);

        await f.GiveHistoryAsync();

        f.Service.IsStopped(History).ShouldBeFalse();
    }

    [Fact]
    public async Task Load_NoFileAndNoAccess_CannotOpenAndNoNewRecord()
    {
        var f = new ConsentFixture();
        f.Rows.Hooked!.BeforeReadAllText = path =>
        {
            if (path == f.ConsentsPath)
            {
                throw new UnauthorizedAccessException("not for this account");
            }
        };

        f.Store.Load().Problem.ShouldBe(ConsentRecordProblem.CannotOpen);
        await Should.ThrowAsync<IOException>(() => f.Service.GiveAsync(History, Ct));

        f.Fs.File.Exists(f.ConsentsPath).ShouldBeFalse();
    }

    [Fact]
    public async Task ProjectKey_StartNotDone_Refused()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();

        var result = await new UsageHistoryProjectKey(f.Store, f.Snapshots, new ConsentStartupState()).StartNewProjectKeyAsync(Ct);

        result.ShouldBe(NewProjectKeyResult.NotGiven);
    }

    [Theory]
    [InlineData(History)]
    [InlineData(Names)]
    public async Task Pass_StopWhileItRuns_StoresNoMoreOfTheKind(string kind)
    {
        var h = new PassHarness();
        await h.GiveBothAsync();
        h.AddClaude("s1");
        h.Claude.Parse = (group, options) =>
        {
            h.Fx.Service.StopStoring(kind);
            return h.DefaultParseResult(group, options);
        };

        await h.RunAsync();

        var names = h.Fx.Fs.Path.Combine(h.Fx.Folder, "names");
        (h.Fx.Fs.Directory.Exists(names) ? h.Fx.Fs.Directory.GetFiles(names) : []).ShouldBeEmpty();
        if (kind == History)
        {
            h.StoredRows().ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task Pass_RecordReadableAgainAfterAnUnsavedWithdrawal_StoresNothing()
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.AddClaude("s1");
        var release = Problem.Break(h.Fx, Problem.Locked);
        await Should.ThrowAsync<IOException>(() => h.Fx.Service.WithdrawAsync(History, Ct));
        release();

        await h.RunAsync();

        h.Fx.Service.StateOf(History).ShouldBe(ConsentState.Given);
        h.StoredRows().ShouldBeEmpty();
    }

    [Fact]
    public async Task Stop_WriteOfTheRecordFails_Stays()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        f.Rows.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination == f.ConsentsPath)
            {
                throw new IOException("the disk is full");
            }
        };

        await Should.ThrowAsync<IOException>(() => f.Service.WithdrawAsync(History, Ct));

        f.Gate.IsGiven(History).ShouldBeFalse();
    }

    [Fact]
    public async Task Stop_StoreLockNotFree_Stays()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var holder = Task.Run(
            () => f.Snapshots.RunExclusiveAsync(
                _ =>
                {
                    held.Set();
                    release.Wait();
                },
                Ct),
            TestContext.Current.CancellationToken);
        held.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken).ShouldBeTrue();
        using var giveUp = new CancellationTokenSource(TimeSpan.FromSeconds(1));

        var thrown = await Record.ExceptionAsync(() => f.Service.WithdrawAsync(History, giveUp.Token));
        release.Set();
        await holder;

        thrown.ShouldNotBeNull();
        f.Gate.IsGiven(History).ShouldBeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task View_RecordUnavailableAfterAClearOrWithOnlyTheKey_AsksNothing(bool onlyKey)
    {
        var f = new ConsentFixture();
        await WithRowsAsync(f);
        (await f.NewClear().ClearAsync(Ct)).ShouldBe(ClearResult.Done);
        if (onlyKey)
        {
            foreach (var file in f.Fs.Directory.GetFiles(f.Folder).Where(path => !path.EndsWith("salt.json", StringComparison.Ordinal)))
            {
                f.Fs.File.Delete(file);
            }
        }

        Problem.Break(f, Problem.Locked);

        var view = await ViewAsync(f);

        view.UsageHistory.Asks.ShouldBeFalse();
        view.AgentNames.Asks.ShouldBeFalse();
    }

    [Fact]
    public async Task Clear_RecordUnavailableWithNamesStored_DeletesRowsAndNames()
    {
        var h = new PassHarness();
        await h.GiveBothAsync();
        h.AddClaude("s1");
        await h.RunAsync();
        var names = h.Fx.Fs.Path.Combine(h.Fx.Folder, "names");
        h.Fx.Fs.Directory.GetFiles(names).ShouldNotBeEmpty();
        Problem.Break(h.Fx, Problem.Locked);

        (await h.Fx.NewClear().ClearAsync(Ct)).ShouldBe(ClearResult.Done);

        (h.Fx.Fs.Directory.Exists(names) ? h.Fx.Fs.Directory.GetFiles(names) : []).ShouldBeEmpty();
        h.StoredRows().ShouldBeEmpty();
    }

    [Fact]
    public async Task View_ProblemComesFromTheSameReadAsTheAnswers()
    {
        var f = new ConsentFixture();
        await WithRowsAsync(f);
        var files = Substitute.For<IUsageHistoryFiles>();
        files.Read().Returns(new UsageHistoryFileFacts(
            [], [], [], 0, false, true, true, f.Root, new FolderFlags(false, false, false, false),
            RecordProblem: ConsentRecordProblem.CannotOpen));

        var view = await new GetUsageHistoryConsentQueryHandler(
                f.Service, new OwnSessionsStatusReader(new FakeOwnFolders(), f.Store, Key(f)), files, f.Catalogue)
            .Handle(new GetUsageHistoryConsentQuery(), Ct);

        view.OwnSessions.Notices.Select(n => n.Id).ShouldContain("record-cannot-open");
        view.OwnSessions.Notices.Select(n => n.Id).ShouldNotContain("record-lost");
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task Load_FileHeldOpenOnARealDisk_CannotOpenAndKept()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "File sharing locks are Windows behaviour.");
        var root = Path.Combine(Path.GetTempPath(), "si-consent-" + Guid.NewGuid().ToString("N"));
        try
        {
            var f = new ConsentFixture(new FileSystem(), root, new UserOnlyFileAccess(), new UserOnlyFolderAccess());
            await f.GiveHistoryAsync();
            await using (new FileStream(f.ConsentsPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                f.Store.Load().Problem.ShouldBe(ConsentRecordProblem.CannotOpen);
                await Should.ThrowAsync<IOException>(() => f.Service.DeclineAsync(History, Ct));
            }

            f.AsideFiles().ShouldBeEmpty();
            f.Service.StateOf(History).ShouldBe(ConsentState.Given);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
