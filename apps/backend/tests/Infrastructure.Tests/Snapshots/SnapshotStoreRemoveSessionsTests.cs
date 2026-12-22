using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Snapshots.StoreFixture;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>Removing the sessions that the index excludes from the store (#552, ADR-0008 amendment of #580): one journalled write.</summary>
public sealed class SnapshotStoreRemoveSessionsTests
{
    private static readonly ContributionIdBuilder Ids = new();

    private readonly StoreFixture fx = new();

    private static CancellationToken Ct => CancellationToken.None;

    private static SessionKeyRef Claude(string session) => new("claude", session);

    private static SessionKeyRef Copilot(string session) => new("copilot", session);

    private static NameRecord Skill(ContributionRecord slice, int count) => new(slice.ContributionId, NameKinds.Skill, "review", count);

    /// <summary>Claude s1 (file a), Claude s2 (file b, the control that must stay) and the session total of Copilot s1, with name rows of both slices.</summary>
    private async Task<(ContributionRecord S1, ContributionRecord S2, ContributionRecord Total)> SeedAsync()
    {
        await fx.GrantAsync();
        fx.Gate.Given.Add(ConsentKinds.AgentNames);
        var s1 = fx.Slice("a", Day(12, 20), session: "s1");
        var s2 = fx.Slice("b", Day(12, 20), session: "s2");
        var total = fx.Total(SessionTotalKinds.PremiumRequests, Day(12, 20), 5);
        (await fx.UpsertAsync([s1, s2, total], [Skill(s1, 1), Skill(s2, 2)])).ShouldBe(SnapshotStoreResult.Written);
        return (s1, s2, total);
    }

    private Dictionary<string, string> Snapshot() =>
        fx.Fs.Directory.GetFiles(fx.Root, "*", SearchOption.AllDirectories).ToDictionary(f => f, f => fx.Fs.File.ReadAllText(f));

    private string IndexText() => fx.Fs.File.ReadAllText(fx.IndexPath);

    [Theory]
    [InlineData("not-held")]
    [InlineData("held-for-good")]
    [InlineData("held-until-complete")]
    public async Task Store_RemoveSessions_RowsNamesEntriesAndFileListGone_HeldOrNot(string hold)
    {
        var (s1, s2, total) = await SeedAsync();
        if (hold == "held-for-good")
        {
            // The kept file "a" is not listed any more: held for good.
            var held = await fx.UpsertSessionsAsync([fx.Slice("c", Day(12, 20), session: "s1")], [Read("s1", ReadKind.Complete, false, "c")]);
            held.Held.Single().Reason.ShouldBe(HoldReason.FileMissing);
        }
        else if (hold == "held-until-complete")
        {
            var held = await fx.UpsertSessionsAsync(
                [fx.Slice("a", Day(12, 20), tokens: 1, read: ReadKind.Incomplete, session: "s1")], [Read("s1", ReadKind.Incomplete, false, "a")]);
            held.Held.Single().Reason.ShouldBe(HoldReason.IncompleteWouldLower);
        }

        var s1Key = Ids.SessionKey("claude", "s1");
        var totalKey = Ids.SessionKey("copilot", "s1");
        fx.Stored("2026-12").Select(r => r.ContributionId).ShouldBe([s1.ContributionId, s2.ContributionId, total.ContributionId], ignoreOrder: true);
        fx.StoredNames("2026-12").Count.ShouldBe(2);
        IndexText().ShouldContain(s1Key);
        IndexText().ShouldContain(totalKey);

        (await fx.Store.RemoveSessionsAsync([Claude("s1"), Copilot("s1")], Ct)).ShouldBe(SnapshotStoreResult.Written);

        fx.Stored("2026-12").Select(r => r.ContributionId).ShouldBe([s2.ContributionId]);
        fx.StoredNames("2026-12").Select(n => n.ContributionId).ShouldBe([s2.ContributionId]);
        IndexText().ShouldNotContain(s1Key);
        IndexText().ShouldNotContain(totalKey);
        IndexText().ShouldNotContain(s1.ContributionId);
        IndexText().ShouldNotContain(total.ContributionId);
        IndexText().ShouldContain(s2.ContributionId);
        fx.Fs.File.Exists(fx.JournalPath).ShouldBeFalse();
        var read = await fx.Store.ReadAsync(Ct);
        read.Rows.Select(r => r.ContributionId).ShouldBe([s2.ContributionId]);
    }

    [Fact]
    public async Task Store_RemoveSessions_NamesNotGiven_NameRowsStillRemoved()
    {
        var (s1, s2, _) = await SeedAsync();
        fx.Gate.Given.Remove(ConsentKinds.AgentNames);
        fx.StoredNames("2026-12").Count.ShouldBe(2);

        (await fx.Store.RemoveSessionsAsync([Claude("s1")], Ct)).ShouldBe(SnapshotStoreResult.Written);

        fx.StoredNames("2026-12").Select(n => n.ContributionId).ShouldBe([s2.ContributionId]);
        fx.Stored("2026-12").Select(r => r.ContributionId).ShouldNotContain(s1.ContributionId);
    }

    [Theory]
    [InlineData("salt-missing")]
    [InlineData("journal-unreadable")]
    [InlineData("index-unreadable")]
    [InlineData("marker-present")]
    public async Task Store_RemoveSessions_Paused_NothingDeleted(string pause)
    {
        var (s1, s2, _) = await SeedAsync();
        string? saved = null;
        string? path = null;
        switch (pause)
        {
            case "salt-missing":
                path = fx.SaltPath;
                saved = fx.Fs.File.ReadAllText(path);
                fx.Fs.File.Delete(path);
                break;
            case "journal-unreadable":
                path = fx.JournalPath;
                fx.Fs.File.WriteAllText(path, "not json");
                break;
            case "index-unreadable":
                path = fx.IndexPath;
                saved = fx.Fs.File.ReadAllText(path);
                fx.Fs.File.WriteAllText(path, "not json");
                break;
            default:
                path = fx.MarkerPath;
                fx.Fs.File.WriteAllText(path, "{}");
                break;
        }

        var before = Snapshot();
        fx.Stored("2026-12").Count.ShouldBe(3);

        var result = await fx.Store.RemoveSessionsAsync([Claude("s1")], Ct);

        result.ShouldNotBe(SnapshotStoreResult.Written);
        Snapshot().ShouldBe(before);

        // Control: once the pause is lifted, the same call does delete.
        if (saved is null)
        {
            fx.Fs.File.Delete(path);
        }
        else
        {
            fx.Fs.File.WriteAllText(path, saved);
        }

        (await fx.Store.RemoveSessionsAsync([Claude("s1")], Ct)).ShouldBe(SnapshotStoreResult.Written);
        fx.Stored("2026-12").Select(r => r.ContributionId).ShouldNotContain(s1.ContributionId);
        fx.Stored("2026-12").Select(r => r.ContributionId).ShouldContain(s2.ContributionId);
    }

    [Fact]
    public async Task Store_RemoveSessions_NoConsent_Refused()
    {
        var (s1, _, _) = await SeedAsync();
        fx.Gate.Given.Remove(ConsentKinds.UsageHistory);
        var before = Snapshot();
        fx.Stored("2026-12").Count.ShouldBe(3);

        (await fx.Store.RemoveSessionsAsync([Claude("s1")], Ct)).ShouldBe(SnapshotStoreResult.NoConsent);

        Snapshot().ShouldBe(before);

        // Control: with the consent back, the same call deletes.
        fx.Gate.Given.Add(ConsentKinds.UsageHistory);
        (await fx.Store.RemoveSessionsAsync([Claude("s1")], Ct)).ShouldBe(SnapshotStoreResult.Written);
        fx.Stored("2026-12").Select(r => r.ContributionId).ShouldNotContain(s1.ContributionId);
    }

    [Fact]
    public async Task Store_RemoveSessions_NothingStored_NoWrite()
    {
        var (s1, _, _) = await SeedAsync();
        var before = Snapshot();
        var moves = 0;
        fx.Hooked!.BeforeMove = (_, _) => moves++;

        (await fx.Store.RemoveSessionsAsync([Claude("never-stored"), Copilot("never-stored")], Ct)).ShouldBe(SnapshotStoreResult.Written);

        moves.ShouldBe(0);
        Snapshot().ShouldBe(before);

        // Control: the same call for a stored session does write (journal, files, index).
        (await fx.Store.RemoveSessionsAsync([Claude("s1")], Ct)).ShouldBe(SnapshotStoreResult.Written);
        moves.ShouldBeGreaterThan(0);
        fx.Stored("2026-12").Select(r => r.ContributionId).ShouldNotContain(s1.ContributionId);
    }

    [Fact]
    public async Task Store_RemoveSessions_KilledAfterJournal_RolledForwardAtStart()
    {
        var (s1, s2, total) = await SeedAsync();
        fx.Gate.Given.Remove(ConsentKinds.AgentNames);
        fx.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination.EndsWith(".jsonl", StringComparison.Ordinal))
            {
                throw new IOException("The process was killed before a month file was written.");
            }
        };

        await Should.ThrowAsync<IOException>(() => fx.Store.RemoveSessionsAsync([Claude("s1"), Copilot("s1")], Ct));

        fx.Hooked.BeforeMove = null;
        fx.Fs.File.Exists(fx.JournalPath).ShouldBeTrue();
        fx.Stored("2026-12").Count.ShouldBe(3);
        fx.StoredNames("2026-12").Count.ShouldBe(2);

        // A new process: recovery rolls the journal forward, names consent off as it was at the kill.
        fx.NewStore();
        (await fx.Store.RecoverAsync(Ct)).ShouldBe(SnapshotStoreResult.Written);

        fx.Fs.File.Exists(fx.JournalPath).ShouldBeFalse();
        fx.Stored("2026-12").Select(r => r.ContributionId).ShouldBe([s2.ContributionId]);
        fx.StoredNames("2026-12").Select(n => n.ContributionId).ShouldBe([s2.ContributionId]);
        IndexText().ShouldNotContain(s1.ContributionId);
        IndexText().ShouldNotContain(total.ContributionId);
        IndexText().ShouldNotContain(Ids.SessionKey("claude", "s1"));
        IndexText().ShouldContain(s2.ContributionId);
    }

    [Fact]
    public async Task Store_RemoveSessions_OtherSessionsUntouched()
    {
        var (s1, s2, total) = await SeedAsync();
        var otherSameMonth = fx.Slice("c", Day(12, 21), session: "s3");
        (await fx.UpsertAsync([otherSameMonth], [Skill(otherSameMonth, 4)])).ShouldBe(SnapshotStoreResult.Written);
        var s2Before = fx.Stored("2026-12").Single(r => r.ContributionId == s2.ContributionId);

        (await fx.Store.RemoveSessionsAsync([Claude("s1")], Ct)).ShouldBe(SnapshotStoreResult.Written);

        fx.Stored("2026-12").Select(r => r.ContributionId).ShouldBe([s2.ContributionId, total.ContributionId, otherSameMonth.ContributionId], ignoreOrder: true);
        fx.Stored("2026-12").Single(r => r.ContributionId == s2.ContributionId).ShouldBe(s2Before);
        fx.StoredNames("2026-12").Select(n => n.ContributionId).ShouldBe([s2.ContributionId, otherSameMonth.ContributionId], ignoreOrder: true);
        IndexText().ShouldContain(Ids.SessionKey("claude", "s2"));
        IndexText().ShouldContain(Ids.SessionKey("claude", "s3"));
        IndexText().ShouldContain(Ids.SessionKey("copilot", "s1"));
        IndexText().ShouldNotContain(s1.ContributionId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Store_JournalWithPurge_ReadOverlayHidesRemovedRows(bool namesGiven)
    {
        var (s1, s2, _) = await SeedAsync();
        if (!namesGiven)
        {
            fx.Gate.Given.Remove(ConsentKinds.AgentNames);
        }

        fx.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination.EndsWith(".jsonl", StringComparison.Ordinal))
            {
                throw new IOException("The process was killed before a month file was written.");
            }
        };

        await Should.ThrowAsync<IOException>(() => fx.Store.RemoveSessionsAsync([Claude("s1")], Ct));

        fx.Hooked.BeforeMove = null;
        fx.Fs.File.Exists(fx.JournalPath).ShouldBeTrue();
        fx.Stored("2026-12").Select(r => r.ContributionId).ShouldContain(s1.ContributionId);
        fx.StoredNames("2026-12").Select(n => n.ContributionId).ShouldContain(s1.ContributionId);

        var read = await fx.Store.ReadAsync(Ct);

        read.Rows.Select(r => r.ContributionId).ShouldNotContain(s1.ContributionId);
        read.Rows.Select(r => r.ContributionId).ShouldContain(s2.ContributionId);
        read.Names.Select(n => n.ContributionId).ShouldNotContain(s1.ContributionId);
        read.Names.Select(n => n.ContributionId).ShouldContain(s2.ContributionId);
    }
}
