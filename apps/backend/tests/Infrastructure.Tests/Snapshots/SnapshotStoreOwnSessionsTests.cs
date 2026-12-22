using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Tests.Consent;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Consent.OwnSessionsFixture;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>The store over the own-sessions gate: what each of the eleven gate questions does while paused (issue #657).</summary>
public sealed class SnapshotStoreOwnSessionsTests
{
    private static CancellationToken Ct => CancellationToken.None;

    private readonly OwnSessionsPass p = new();

    private OwnSessionsFixture O => p.O;

    private async Task GiveBothAsync()
    {
        (await O.Service.GiveAsync(ConsentKinds.UsageHistory, Shown(), Ct)).ShouldBe(ConsentChangeResult.Done);
        (await O.Service.GiveAsync(ConsentKinds.AgentNames, Shown(), Ct)).ShouldBe(ConsentChangeResult.Done);
        await O.Fx.Rows.RefreshHasherAsync();
    }

    private (ContributionRecord Slice, NameRecord Name) RowWithName()
    {
        var slice = O.Fx.Rows.Slice("main.jsonl", StoreFixture.Day(12, 20), session: "s1");
        return (slice, new NameRecord(slice.ContributionId, NameKinds.Skill, "review", 1));
    }

    private async Task CrashAfterJournalAsync()
    {
        var (slice, name) = RowWithName();
        O.Fx.Rows.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination.EndsWith(".jsonl", StringComparison.Ordinal))
            {
                throw new IOException("The process was killed before a month file was written.");
            }
        };

        await Should.ThrowAsync<IOException>(() => p.Decorated.UpsertAsync([slice], [name], StoreFixture.SessionsOf([slice]), StoreFixture.Built, Ct));
        O.Fx.Rows.Hooked.BeforeMove = null;
        O.Fx.Fs.File.Exists(O.Fx.Rows.JournalPath).ShouldBeTrue();
    }

    [Fact]
    public async Task Recover_FlagRaisedAfterTheLastHistoryCheck_WritesAndAppliesNamesAndDeletesTheJournal()
    {
        // Red under the rejected design (the decorator gating both kinds): the names question would then read the raised flag, so
        // RollForward would drop the names and then delete the journal. Under this design the names question is the inner gate's.
        await GiveBothAsync();
        await CrashAfterJournalAsync();
        O.Folders.Reading = NoFlag;
        O.Folders.Then(NoFlag);
        O.Folders.Then(Raised(ClaudeOtherOwner()));

        (await p.Decorated.RecoverAsync(Ct)).ShouldBe(SnapshotStoreResult.Written);

        O.Fx.Rows.Stored("2026-12").ShouldNotBeEmpty();
        O.Fx.Rows.StoredNames("2026-12").ShouldNotBeEmpty();
        O.Fx.Fs.File.Exists(O.Fx.Rows.JournalPath).ShouldBeFalse();
    }

    [Fact]
    public async Task RemoveSessions_WhilePaused_RefusedAndDeletesNothing()
    {
        await GiveBothAsync();
        var (slice, _) = RowWithName();
        (await p.Decorated.UpsertAsync([slice], [], StoreFixture.SessionsOf([slice]), StoreFixture.Built, Ct)).Result.ShouldBe(SnapshotStoreResult.Written);
        var before = O.Fx.Rows.Stored("2026-12");
        O.Folders.Reading = Raised(ClaudeOtherOwner());

        (await p.Decorated.RemoveSessionsAsync([new SessionKeyRef("claude", "s1")], Ct)).ShouldBe(SnapshotStoreResult.NoConsent);

        O.Fx.Rows.Stored("2026-12").ShouldBe(before);
    }

    [Fact]
    public async Task StartNewProjectKey_WhilePaused_NotGiven()
    {
        await GiveBothAsync();
        O.Folders.Reading = Raised(ClaudeOtherOwner());

        (await O.Fx.NewProjectKeyOn(p.Decorated).StartNewProjectKeyAsync(Ct)).ShouldBe(NewProjectKeyResult.NotGiven);
    }

    [Fact]
    public async Task Read_WhilePaused_StillLaysTheJournalOverIncludingNames()
    {
        await GiveBothAsync();
        await CrashAfterJournalAsync();
        O.Folders.Reading = Raised(ClaudeOtherOwner());

        var read = await p.Decorated.ReadAsync(Ct);

        read.Rows.ShouldNotBeEmpty();
        read.Names.ShouldNotBeEmpty();
        O.Fx.Fs.File.Exists(O.Fx.Rows.JournalPath).ShouldBeTrue();
    }

    [Fact]
    public async Task Upsert_WhilePaused_NoConsentAndNothingWritten()
    {
        await GiveBothAsync();
        var (slice, _) = RowWithName();
        O.Folders.Reading = Raised(ClaudeOtherOwner());

        (await p.Decorated.UpsertAsync([slice], [], StoreFixture.SessionsOf([slice]), StoreFixture.Built, Ct)).Result.ShouldBe(SnapshotStoreResult.NoConsent);

        O.Fx.Rows.Stored("2026-12").ShouldBeEmpty();
    }
}
