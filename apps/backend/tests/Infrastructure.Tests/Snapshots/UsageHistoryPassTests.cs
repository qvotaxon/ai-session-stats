using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using SessionInsights.Application.Snapshots;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Sessions;
using SessionInsights.Infrastructure.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>
/// The usage history writer's pass against the real consent layer and the real store on a mock file system. Only the session list and
/// the readers are fakes, because they sit at the boundary of the pass.
/// </summary>
public sealed class UsageHistoryPassTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    [Fact]
    public async Task Writer_NoConsent_DoesNotDiscoverOrParse()
    {
        var h = new PassHarness();
        h.AddClaude("s1");

        await h.RunAsync();

        await h.Index.DidNotReceive().GetAllAsync(Arg.Any<CancellationToken>());
        h.Claude.DiscoverCalls.ShouldBe(0);
        h.Copilot.DiscoverCalls.ShouldBe(0);
        h.Claude.ParseCalls.ShouldBeEmpty();
        h.Store.Upserts.ShouldBeEmpty();
        h.Store.WatermarkReads.ShouldBe(0);
    }

    [Fact]
    public async Task Writer_NoConsent_WritesNothingAndCreatesNoFolder()
    {
        var h = new PassHarness();
        h.AddClaude("s1");

        await h.RunAsync();

        h.Fx.Fs.Directory.Exists(h.Fx.Folder).ShouldBeFalse();
        h.Fx.AllFiles().ShouldBeEmpty();
    }

    [Fact]
    public async Task Writer_ConsentStartupNotFinished_NoPass()
    {
        var h = new PassHarness(startupFinished: false);
        await h.GiveHistoryAsync();
        h.AddClaude("s1");

        await h.RunAsync();

        await h.Index.DidNotReceive().GetAllAsync(Arg.Any<CancellationToken>());
        h.Store.Upserts.ShouldBeEmpty();
        h.StoredRows().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Writer_SaltLost_NothingWritten(bool unreadable)
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.AddClaude("s1");
        if (unreadable)
        {
            h.Fx.Fs.File.WriteAllText(h.Fx.Rows.SaltPath, "{ not json");
        }
        else
        {
            h.Fx.Fs.File.Delete(h.Fx.Rows.SaltPath);
        }

        await h.RunAsync();

        h.Claude.ParseCalls.ShouldBeEmpty();
        h.Store.Upserts.ShouldBeEmpty();
        h.StoredRows().ShouldBeEmpty();
    }

    [Fact]
    public async Task Writer_FirstPass_WritesTheSession()
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.AddClaude("s1");

        await h.RunAsync();

        h.StoredRows().Select(r => r.SessionId).ShouldBe(["s1"]);
        h.Tracker.Count.ShouldBe(0);
    }

    [Fact]
    public async Task Writer_UnchangedSignature_NotParsedAgain()
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.AddClaude("s1");

        await h.RunAsync();
        await h.RunAsync();

        h.Claude.ParseCalls.Count.ShouldBe(1);
        h.Store.Upserts.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Writer_ChangedSignature_ParsedAgain()
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.AddClaude("s1");

        await h.RunAsync();
        h.AddClaude("s1", signature: "sig2");
        await h.RunAsync();

        h.Claude.ParseCalls.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Writer_NamesConsentOff_NoNameRows()
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.AddClaude("s1");
        h.Claude.Parse = (group, _) => new ParseResult(
            new Session { Id = group.SessionId, Source = SessionSource.Claude },
            [PassHarness.Row(group.SessionId)],
            [new NameRecord(PassHarness.Row(group.SessionId).ContributionId, NameKinds.Skill, "skill-a", 1)])
        {
            FilesRead = [PassHarness.File()],
        };

        await h.RunAsync();

        h.Claude.ParseCalls.Single().Options.Names.ShouldBeFalse();
        h.Claude.ParseCalls.Single().Options.Contributions.ShouldBeTrue();
        h.Store.Upserts.Single().Names.ShouldBeEmpty();
    }

    [Fact]
    public async Task Writer_NamesConsentGiven_NameRowsWritten()
    {
        var h = new PassHarness();
        await h.GiveBothAsync();
        h.AddClaude("s1");

        await h.RunAsync();

        h.Claude.ParseCalls.Single().Options.Names.ShouldBeTrue();
        h.Store.Upserts.Single().Names.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Writer_RowsWithoutFilesRead_NotWritten()
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.AddClaude("s1");
        h.AddClaude("s2");
        h.Claude.Parse = (group, _) => new ParseResult(
            new Session { Id = group.SessionId, Source = SessionSource.Claude },
            [PassHarness.Row(group.SessionId)],
            null)
        {
            FilesRead = group.SessionId == "s1" ? [] : [PassHarness.File()],
        };

        await h.RunAsync();

        h.Store.Upserts.Single().Sessions.Select(s => s.SessionId).ShouldBe(["s2"]);
        h.StoredRows().Select(r => r.SessionId).Distinct().ShouldBe(["s2"]);
    }

    [Fact]
    public async Task Writer_ParseReturnsNull_NotRecordedAndTriedAgain()
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.AddClaude("s1");
        var calls = 0;
        h.Claude.Parse = (group, options) => ++calls == 1 ? null : h.DefaultParseResult(group, options);

        await h.RunAsync();
        await h.RunAsync();

        h.Claude.ParseCalls.Count.ShouldBe(2);
        h.StoredRows().Select(r => r.SessionId).ShouldBe(["s1"]);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task Writer_ContinuationOnly_FromFolderCount(int folderCount, bool expected)
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.AddClaude("s1", folderCount: folderCount);

        await h.RunAsync();

        h.Store.Upserts.Single().Sessions.Single().ContinuationOnly.ShouldBe(expected);
        h.Store.Upserts.Single().Sessions.Single().Files.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData("C:/work/app")]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task Writer_StampsProjectHashAndSaltId_FromCwd(string? cwd)
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        await h.Fx.Rows.RefreshHasherAsync();
        h.AddClaude("s1", cwd: cwd);

        await h.RunAsync();

        var hasher = h.Fx.Rows.Hasher;
        var row = h.Store.Upserts.Single().Contributions.Single();
        row.SaltId.ShouldBe(hasher.SaltId);
        row.ProjectHash.ShouldBe(hasher.Hash(string.IsNullOrWhiteSpace(cwd) ? string.Empty : cwd));
        row.ProjectHash.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task Writer_PassesWatermarkAsNotBefore()
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        var cleared = PassHarness.Start.AddHours(-3);
        (await h.Fx.Snapshots.ClearAsync(cleared, Ct)).ShouldBe(SnapshotStoreResult.Written);
        h.AddClaude("s1");

        await h.RunAsync();

        h.Claude.ParseCalls.Single().Options.NotBefore.ShouldBe(cleared);
    }

    [Fact]
    public async Task Writer_NoClear_NotBeforeIsNull()
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.AddClaude("s1");

        await h.RunAsync();

        h.Claude.ParseCalls.Single().Options.NotBefore.ShouldBeNull();
    }

    [Fact]
    public async Task Writer_BuiltAtTakenBeforeWatermarkRead()
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.AddClaude("s1");
        h.Store.OnReadClearedAt = () => h.Clock.Advance(TimeSpan.FromMinutes(1));

        await h.RunAsync();

        h.Store.Upserts.Single().BuiltAt.ShouldBe(PassHarness.Start);
    }

    [Fact]
    public async Task Writer_RefusedBatch_ReparsedNextPass()
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.AddClaude("s1");
        h.Store.UpsertOverride = () => new SnapshotUpsertResult(SnapshotStoreResult.BatchBuiltBeforeClear, []);

        await h.RunAsync();
        h.Store.UpsertOverride = null;
        await h.RunAsync();

        h.Claude.ParseCalls.Count.ShouldBe(2);
        h.StoredRows().Select(r => r.SessionId).ShouldBe(["s1"]);
    }

    [Fact]
    public async Task Writer_ReportForkAndEvolveSession_NeverWritten()
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.AddClaude("fork", listed: false);
        h.AddClaude("s1");

        await h.RunAsync();

        h.Claude.ParseCalls.Select(c => c.Group.SessionId).ShouldBe(["s1"]);
        h.StoredRows().Select(r => r.SessionId).Distinct().ShouldBe(["s1"]);
    }

    [Fact]
    public async Task Writer_SessionOfAnotherSourceWithTheSameId_NotMixedUp()
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.AddClaude("shared", listed: false);
        h.Copilot.Groups.Add(new SessionFileGroup("shared", "sig", ["C:/copilot/shared/events.jsonl"]));
        h.Listed.Add(new Session { Id = "shared", Source = SessionSource.Copilot });

        await h.RunAsync();

        h.Claude.ParseCalls.ShouldBeEmpty();
        h.Copilot.ParseCalls.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Writer_LogsCountOnly()
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.AddClaude("secret-session-id", cwd: "C:/secret/client-project");
        h.Claude.Parse = (group, _) => new ParseResult(
            new Session { Id = group.SessionId, Source = SessionSource.Claude, Cwd = "C:/secret/client-project" },
            [PassHarness.Row(group.SessionId, model: "secret-model")],
            null)
        {
            FilesRead = [PassHarness.File()],
        };

        await h.RunAsync();

        h.Logger.Entries.ShouldNotBeEmpty();
        foreach (var text in h.Logger.AllText())
        {
            text.ShouldNotContain("secret");
        }
    }

    [Fact]
    public async Task Writer_ConsentRecordUnreadableAtWatermarkRead_NoUpsert()
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.AddClaude("s1");
        h.Store.OnReadClearedAt = () => h.Fx.Fs.File.WriteAllText(h.Fx.ConsentsPath, "{ not json");

        await h.RunAsync();

        h.Store.Upserts.ShouldBeEmpty();
        h.Claude.ParseCalls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Writer_ClearedJsonUnreadable_NoUpsert()
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        await h.Fx.Snapshots.ClearAsync(PassHarness.Start.AddHours(-1), Ct);
        h.Fx.Fs.File.WriteAllText(h.Fx.Fs.Path.Combine(h.Fx.Folder, "cleared.json"), "{ not json");
        h.AddClaude("s1");

        await h.RunAsync();

        h.Store.Upserts.ShouldBeEmpty();
        h.Claude.ParseCalls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Writer_ConsentWithdrawnThenGivenAgain_ParsesEveryGroupAgain()
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.AddClaude("s1");
        await h.RunAsync();
        h.Claude.ParseCalls.Count.ShouldBe(1);

        (await h.Fx.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct)).ShouldBe(ConsentChangeResult.Done);
        await h.RunAsync();
        h.Tracker.Count.ShouldBeNull();
        await h.GiveHistoryAsync();
        await h.RunAsync();

        h.Claude.ParseCalls.Count.ShouldBe(2);
        h.StoredRows().Select(r => r.SessionId).ShouldBe(["s1"]);
    }

    [Fact]
    public async Task Writer_SaltIdChanged_ParsesEveryGroupAgain()
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.AddClaude("s1");
        await h.RunAsync();

        h.Store.HasherOverride = new ProjectHasher("another-salt", [1, 2, 3]);
        await h.RunAsync();

        h.Claude.ParseCalls.Count.ShouldBe(2);
        h.Store.Upserts.Last().Contributions.Single().SaltId.ShouldBe("another-salt");
    }

    [Fact]
    public async Task Writer_WatermarkMoved_ParsesEveryGroupAgain()
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.AddClaude("s1");
        await h.RunAsync();

        (await h.Fx.Snapshots.ClearAsync(PassHarness.Start.AddMinutes(-1), Ct)).ShouldBe(SnapshotStoreResult.Written);
        await h.RunAsync();

        h.Claude.ParseCalls.Count.ShouldBe(2);
        h.Claude.ParseCalls.Last().Options.NotBefore.ShouldBe(PassHarness.Start.AddMinutes(-1));
    }

    [Fact]
    public async Task Writer_HeldSession_CountedAfterThePass()
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.AddClaude("s1");
        h.Store.UpsertOverride = () => new SnapshotUpsertResult(SnapshotStoreResult.Written, [new HeldSession("claude", "s1", HoldReason.FileMissing)]);

        await h.RunAsync();

        h.Tracker.Count.ShouldBe(1);
    }
}
