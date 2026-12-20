using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Snapshots.StoreFixture;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

public sealed class SnapshotStoreTests
{
    private readonly StoreFixture fx = new();

    private async Task<StoreFixture> ReadyAsync()
    {
        await fx.GrantAsync();
        return fx;
    }

    [Fact]
    public async Task Upsert_SameContributionTwice_StoresOnce()
    {
        await ReadyAsync();
        var row = fx.Slice("a", Day(12, 20));

        (await fx.UpsertAsync(row)).ShouldBe(SnapshotStoreResult.Written);
        (await fx.UpsertAsync(row)).ShouldBe(SnapshotStoreResult.Written);

        fx.Stored("2026-12").Count.ShouldBe(1);
    }

    [Fact]
    public async Task Upsert_RowNotInBatch_KeepsStoredValue()
    {
        await ReadyAsync();
        var a = fx.Slice("a", Day(12, 20), tokens: 10);
        var b = fx.Slice("b", Day(12, 20), tokens: 20);
        await fx.UpsertAsync(a, b);

        await fx.UpsertAsync(fx.Slice("c", Day(12, 21), tokens: 15));

        var stored = fx.Stored("2026-12");
        stored.Count.ShouldBe(3);
        stored.Single(r => r.ContributionId == a.ContributionId).InputTokens.ShouldBe(10);
        stored.Single(r => r.ContributionId == b.ContributionId).InputTokens.ShouldBe(20);
        stored.Sum(r => r.InputTokens).ShouldBe(45);
    }

    [Fact]
    public async Task Upsert_CompleteReadWithLowerValue_Replaces()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 100));

        await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 40));

        fx.Stored("2026-12").Single().InputTokens.ShouldBe(40);
    }

    [Fact]
    public async Task Upsert_IncompleteReadWithLowerValue_KeepsStored()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 100));

        await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 40, read: ReadKind.Incomplete));
        fx.Stored("2026-12").Single().InputTokens.ShouldBe(100);

        await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 150, read: ReadKind.Incomplete));
        fx.Stored("2026-12").Single().InputTokens.ShouldBe(150);
    }

    [Fact]
    public async Task Upsert_SessionTotalDayRecomputedAcrossMonthBoundary_UpdatesInPlaceNoSecondCopy()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Total(SessionTotalKinds.PremiumRequests, Day(12, 31), requests: 5));

        await fx.UpsertAsync(fx.Total(SessionTotalKinds.PremiumRequests, Day(1, 1, 2027), requests: 6));

        var december = fx.Stored("2026-12").Single();
        december.Day.ShouldBe(Day(12, 31));
        december.Requests.ShouldBe(6);
        fx.Stored("2027-01").ShouldBeEmpty();
        fx.Fs.File.Exists(fx.MonthPath("2027-01")).ShouldBeFalse();
    }

    [Fact]
    public async Task Upsert_SessionTotalReplacedByLaterRead_KeepsSessionTotalKind()
    {
        await ReadyAsync();
        var kind = SessionTotalKinds.Model("m1");
        await fx.UpsertAsync(fx.Total(kind, Day(12, 20), requests: 5));

        await fx.UpsertAsync(fx.Total(kind, Day(12, 20), requests: 3));

        var row = fx.Stored("2026-12").Single();
        row.SessionTotalKind.ShouldBe(kind);
        row.IsSessionTotal.ShouldBeTrue();
        row.Requests.ShouldBe(3);
        fx.Fs.File.ReadAllText(fx.MonthPath("2026-12")).ShouldNotContain("isSessionTotal");
    }

    [Fact]
    public async Task Upsert_CompleteReadWithOtherDays_OldSlicesOfFileRemovedNoDoubleCount()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("f", Day(12, 10), tokens: 30), fx.Slice("f", Day(12, 11), tokens: 20));

        // The same file read again after a change of time zone: the events now fall on other days.
        await fx.UpsertAsync(fx.Slice("f", Day(12, 11), tokens: 20), fx.Slice("f", Day(12, 12), tokens: 30));

        var stored = fx.Stored("2026-12");
        stored.Select(r => r.Day).Order().ShouldBe([Day(12, 11), Day(12, 12)]);
        stored.Sum(r => r.InputTokens).ShouldBe(50);
    }

    [Fact]
    public async Task Upsert_IncompleteReadWithOtherDays_NothingRemoved()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("f", Day(12, 10), tokens: 30));

        await fx.UpsertAsync(fx.Slice("f", Day(12, 12), tokens: 30, read: ReadKind.Incomplete));

        fx.Stored("2026-12").Select(r => r.Day).Order().ShouldBe([Day(12, 10), Day(12, 12)]);
    }

    [Fact]
    public async Task Upsert_CompleteReadWithOtherDaysInOtherMonth_StaleRemovedAcrossMonths()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("f", Day(12, 31), tokens: 30));

        await fx.UpsertAsync(fx.Slice("f", Day(1, 1, 2027), tokens: 30));

        fx.Stored("2026-12").ShouldBeEmpty();
        fx.Stored("2027-01").Single().Day.ShouldBe(Day(1, 1, 2027));
        fx.Fs.File.Exists(fx.PendingPath).ShouldBeFalse();
    }

    [Fact]
    public async Task Upsert_CompleteReadOfOtherFile_DoesNotRemoveSlicesOfThisFile()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("f", Day(12, 10)));

        await fx.UpsertAsync(fx.Slice("g", Day(12, 12)));

        fx.Stored("2026-12").Count.ShouldBe(2);
    }

    [Fact]
    public async Task Upsert_CrossMonthReplace_CrashInWritingPhase_StaleKeptNothingLost()
    {
        await ReadyAsync();
        var stale = fx.Slice("f", Day(12, 31), tokens: 30);
        var fresh = fx.Slice("f", Day(1, 1, 2027), tokens: 30);
        await fx.UpsertAsync(stale);
        fx.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination == fx.MonthPath("2027-01"))
            {
                throw new IOException("The process was killed while the new slice was written.");
            }
        };

        await Should.ThrowAsync<IOException>(() => fx.UpsertAsync(fresh));

        // The marker was written before the new slice, and nothing stale was touched.
        var marker = fx.Fs.File.ReadAllText(fx.PendingPath);
        marker.ShouldContain("\"phase\":\"writing\"");
        marker.ShouldContain(stale.ContributionId);
        fx.Stored("2026-12").Single().ContributionId.ShouldBe(stale.ContributionId);
        fx.Stored("2027-01").ShouldBeEmpty();

        // At the next start the marker is dropped with the stale slice kept; the next complete read converges without a loss.
        fx.Hooked.BeforeMove = null;
        fx.NewStore();
        (await fx.UpsertAsync()).ShouldBe(SnapshotStoreResult.Written);
        fx.Fs.File.Exists(fx.PendingPath).ShouldBeFalse();
        fx.Stored("2026-12").Single().ContributionId.ShouldBe(stale.ContributionId);

        await fx.UpsertAsync(fresh);
        fx.Stored("2026-12").ShouldBeEmpty();
        fx.Stored("2027-01").Single().ContributionId.ShouldBe(fresh.ContributionId);
    }

    [Fact]
    public async Task Upsert_CrossMonthReplace_CrashInDeletingPhase_FinishedAtStart()
    {
        await ReadyAsync();
        var stale = fx.Slice("f", Day(12, 31), tokens: 30);
        var fresh = fx.Slice("f", Day(1, 1, 2027), tokens: 30);
        await fx.UpsertAsync(stale);
        fx.Hooked!.BeforeDelete = path =>
        {
            if (path == fx.MonthPath("2026-12"))
            {
                throw new IOException("The process was killed while the stale slice was deleted.");
            }
        };

        await Should.ThrowAsync<IOException>(() => fx.UpsertAsync(fresh));

        // The new slice is written, and the marker says that the stale one is next.
        fx.Fs.File.ReadAllText(fx.PendingPath).ShouldContain("\"phase\":\"deleting\"");
        fx.Stored("2027-01").Single().ContributionId.ShouldBe(fresh.ContributionId);
        fx.Stored("2026-12").Single().ContributionId.ShouldBe(stale.ContributionId);

        fx.Hooked.BeforeDelete = null;
        fx.NewStore();
        (await fx.UpsertAsync()).ShouldBe(SnapshotStoreResult.Written);

        fx.Fs.File.Exists(fx.PendingPath).ShouldBeFalse();
        fx.Stored("2026-12").ShouldBeEmpty();
        fx.Stored("2027-01").Single().ContributionId.ShouldBe(fresh.ContributionId);

        // The index no longer holds the stale slice: writing it again is an insert, not an update of a deleted row.
        await fx.UpsertAsync(stale);
        fx.Stored("2026-12").Single().ContributionId.ShouldBe(stale.ContributionId);
    }

    [Fact]
    public async Task Write_OrderIsTempFlushThenMove_PreviousMonthIntactOnFailure()
    {
        await ReadyAsync();
        var path = fx.MonthPath("2026-12");
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 10));
        var previous = fx.Fs.File.ReadAllText(path);
        string? tempAtMove = null;
        fx.Hooked!.BeforeMove = (source, destination) =>
        {
            if (destination == path)
            {
                tempAtMove = fx.Fs.File.ReadAllText(source);
                throw new IOException("The move failed.");
            }
        };

        await Should.ThrowAsync<IOException>(() => fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 99)));

        tempAtMove.ShouldNotBeNull().ShouldContain("\"inputTokens\":99");
        fx.Fs.File.ReadAllText(path).ShouldBe(previous);

        // The leftover temp file is removed at the next start.
        fx.Hooked.BeforeMove = null;
        await fx.UpsertAsync();
        fx.FilesUnderFolder().ShouldNotContain(f => f.EndsWith(".tmp", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TmpFiles_LiveInsideDeletableFolders()
    {
        await ReadyAsync();
        fx.Gate.Given.Add(ConsentKinds.AgentNames);
        var sources = new List<string>();
        fx.Hooked!.BeforeMove = (source, _) => sources.Add(source);
        var slice = fx.Slice("a", Day(12, 20));

        await fx.UpsertAsync([slice], [new NameRecord(slice.ContributionId, NameKinds.Skill, "review", 2)]);

        sources.ShouldNotBeEmpty();
        sources.ShouldAllBe(s => s.EndsWith(".tmp", StringComparison.Ordinal));
        sources.ShouldAllBe(s => s.StartsWith(fx.Folder + Path.DirectorySeparatorChar, StringComparison.Ordinal));
        sources.ShouldContain(s => s.StartsWith(fx.NamesFolder + Path.DirectorySeparatorChar, StringComparison.Ordinal));
        fx.Mock!.AllFiles.ShouldNotContain(f => f.EndsWith(".bak", StringComparison.Ordinal) || f.EndsWith(".tmp", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Upsert_LeftoverTmpFiles_RemovedAtStart()
    {
        await ReadyAsync();
        fx.Fs.Directory.CreateDirectory(fx.NamesFolder);
        fx.Fs.File.WriteAllText(fx.MonthPath("2026-12") + ".tmp", "x");
        fx.Fs.File.WriteAllText(fx.NamesPath("2026-12") + ".tmp", "x");

        await fx.UpsertAsync();

        fx.FilesUnderFolder().ShouldNotContain(f => f.EndsWith(".tmp", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Read_TornLastLine_SkipsLineAndKeepsRest()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)), fx.Slice("b", Day(12, 20)));
        fx.Fs.File.AppendAllText(fx.MonthPath("2026-12"), "{\"contributionId\":\"torn\",\"source\":\"cl");

        await fx.UpsertAsync(fx.Slice("c", Day(12, 21)));

        fx.Stored("2026-12").Count.ShouldBe(3);
    }

    [Fact]
    public async Task Read_MalformedLine_LogsWithoutLineContent()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));
        fx.Fs.File.AppendAllText(fx.MonthPath("2026-12"), "SENTINEL-PROMPT-TEXT not json\n");

        await fx.UpsertAsync(fx.Slice("b", Day(12, 21)));

        fx.Logger.Entries.ShouldContain(e => e.Level == Microsoft.Extensions.Logging.LogLevel.Warning);
        fx.Logger.AllText().ShouldAllBe(text => !text.Contains("SENTINEL", StringComparison.Ordinal));
        fx.Logger.AllText().ShouldAllBe(text => !text.Contains(fx.Root, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Upsert_RowBuiltWithOtherSalt_Refused()
    {
        await ReadyAsync();
        var row = fx.Slice("a", Day(12, 20)) with { SaltId = "another-salt" };

        (await fx.UpsertAsync(row)).ShouldBe(SnapshotStoreResult.SaltMismatch);

        fx.Fs.File.Exists(fx.MonthPath("2026-12")).ShouldBeFalse();
    }

    [Fact]
    public async Task Upsert_NamesWithoutAgentNamesConsent_NoNameFile()
    {
        await ReadyAsync();
        var slice = fx.Slice("a", Day(12, 20));

        await fx.UpsertAsync([slice], [new NameRecord(slice.ContributionId, NameKinds.Skill, "review", 2)]);

        fx.Fs.Directory.Exists(fx.NamesFolder).ShouldBeFalse();
        fx.Stored("2026-12").Count.ShouldBe(1);
    }

    [Fact]
    public async Task Upsert_NameRows_StoredUnderTheMonthOfTheirSlice()
    {
        await ReadyAsync();
        fx.Gate.Given.Add(ConsentKinds.AgentNames);
        var slice = fx.Slice("a", Day(12, 20));

        await fx.UpsertAsync([slice], [new NameRecord(slice.ContributionId, NameKinds.Skill, "review", 2)]);

        fx.StoredNames("2026-12").ShouldBe([new NameRecord(slice.ContributionId, NameKinds.Skill, "review", 2)]);
    }

    [Fact]
    public async Task Upsert_CompleteReadWithFewerNames_ReplacesNamesOfSlice()
    {
        await ReadyAsync();
        fx.Gate.Given.Add(ConsentKinds.AgentNames);
        var slice = fx.Slice("a", Day(12, 20));
        await fx.UpsertAsync([slice], [new NameRecord(slice.ContributionId, NameKinds.Skill, "review", 2), new NameRecord(slice.ContributionId, NameKinds.Skill, "plan", 1)]);

        await fx.UpsertAsync([slice], [new NameRecord(slice.ContributionId, NameKinds.Skill, "review", 1)]);

        fx.StoredNames("2026-12").ShouldBe([new NameRecord(slice.ContributionId, NameKinds.Skill, "review", 1)]);
    }

    [Fact]
    public async Task Upsert_ReplacedSlice_TakesItsNameRowsWithIt()
    {
        await ReadyAsync();
        fx.Gate.Given.Add(ConsentKinds.AgentNames);
        var stale = fx.Slice("f", Day(12, 10));
        await fx.UpsertAsync([stale], [new NameRecord(stale.ContributionId, NameKinds.Skill, "review", 1)]);
        var fresh = fx.Slice("f", Day(12, 11));

        await fx.UpsertAsync([fresh], [new NameRecord(fresh.ContributionId, NameKinds.Skill, "review", 1)]);

        fx.StoredNames("2026-12").Select(n => n.ContributionId).ShouldBe([fresh.ContributionId]);
    }

    [Fact]
    public async Task Salt_FirstGrant_CreatesSalt()
    {
        var result = await fx.Store.CreateSaltForGrantAsync(new GrantFacts(false, false, false), CancellationToken.None);

        result.ShouldBe(GrantSaltResult.Created);
        fx.Fs.File.Exists(fx.SaltPath).ShouldBeTrue();
        (await fx.Store.GetProjectHasherAsync(CancellationToken.None)).ShouldNotBeNull().SaltId.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task Salt_FirstGrantAfterDecline_CreatesSalt()
    {
        // A decline is not a give or a withdraw answer, so the consent layer reports no answer at all.
        var result = await fx.Store.CreateSaltForGrantAsync(new GrantFacts(HasGiveOrWithdrawAnswer: false, LatestGiveOrWithdrawIsWithdraw: false, ConsentFileRenamedAsideExists: false), CancellationToken.None);

        result.ShouldBe(GrantSaltResult.Created);
    }

    [Fact]
    public async Task Salt_LostAfterFirstGrant_WritingPausedNoSalt()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));
        fx.Fs.File.Delete(fx.SaltPath);

        (await fx.UpsertAsync(fx.Slice("b", Day(12, 21)))).ShouldBe(SnapshotStoreResult.SaltMissing);

        fx.Fs.File.Exists(fx.SaltPath).ShouldBeFalse();
        fx.Stored("2026-12").Count.ShouldBe(1);
        (await fx.Store.GetProjectHasherAsync(CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task Salt_UnreadableWhileGiven_WritingPausedNothingDeleted()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));
        fx.Fs.File.WriteAllText(fx.SaltPath, "not json");

        (await fx.UpsertAsync(fx.Slice("b", Day(12, 21)))).ShouldBe(SnapshotStoreResult.SaltUnreadable);

        fx.Stored("2026-12").Count.ShouldBe(1);
        fx.Fs.File.ReadAllText(fx.SaltPath).ShouldBe("not json");
    }

    [Fact]
    public async Task Salt_GrantAfterWithdrawal_NewSaltIdOnNewRows()
    {
        await ReadyAsync();
        var firstId = fx.Hasher.SaltId;
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));
        await fx.Store.DeleteHistoryAsync(CancellationToken.None);

        var result = await fx.Store.CreateSaltForGrantAsync(new GrantFacts(true, true, false), CancellationToken.None);
        await fx.RefreshHasherAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));

        result.ShouldBe(GrantSaltResult.Created);
        fx.Hasher.SaltId.ShouldNotBe(firstId);
        fx.Stored("2026-12").Single().SaltId.ShouldBe(fx.Hasher.SaltId);
    }

    [Fact]
    public async Task Salt_GrantAfterLostRecordWithRowsPresent_NoNewSalt()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));
        fx.Fs.File.Delete(fx.SaltPath);

        var result = await fx.Store.CreateSaltForGrantAsync(new GrantFacts(false, false, false), CancellationToken.None);

        result.ShouldBe(GrantSaltResult.NotCreated);
        fx.Fs.File.Exists(fx.SaltPath).ShouldBeFalse();
    }

    [Fact]
    public async Task Salt_GrantAfterLostRecordWithAsideFileOnly_NoNewSalt()
    {
        var result = await fx.Store.CreateSaltForGrantAsync(new GrantFacts(false, false, ConsentFileRenamedAsideExists: true), CancellationToken.None);

        result.ShouldBe(GrantSaltResult.NotCreated);
        fx.Fs.Directory.Exists(fx.Folder).ShouldBeFalse();
    }

    [Fact]
    public async Task Salt_LostAfterLostRecord_WritingPausedNoSalt()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));
        fx.Fs.File.Delete(fx.SaltPath);
        await fx.Store.CreateSaltForGrantAsync(new GrantFacts(false, false, false), CancellationToken.None);

        (await fx.UpsertAsync(fx.Slice("b", Day(12, 21)))).ShouldBe(SnapshotStoreResult.SaltMissing);

        fx.Fs.File.Exists(fx.SaltPath).ShouldBeFalse();
    }

    [Fact]
    public async Task Salt_GrantAfterClear_NoNewSalt()
    {
        await ReadyAsync();
        await fx.Store.ClearAsync(Built, CancellationToken.None);
        var saltBefore = fx.Fs.File.ReadAllText(fx.SaltPath);

        var result = await fx.Store.CreateSaltForGrantAsync(new GrantFacts(true, false, false), CancellationToken.None);

        result.ShouldBe(GrantSaltResult.NotCreated);
        fx.Fs.File.ReadAllText(fx.SaltPath).ShouldBe(saltBefore);
    }

    [Fact]
    public async Task Clear_KeepsSaltAndClearedJson_CreatesNoSalt()
    {
        await ReadyAsync();
        fx.Gate.Given.Add(ConsentKinds.AgentNames);
        var slice = fx.Slice("a", Day(12, 20));
        await fx.UpsertAsync([slice], [new NameRecord(slice.ContributionId, NameKinds.Skill, "review", 1)]);
        var saltBefore = fx.Fs.File.ReadAllText(fx.SaltPath);
        fx.Fs.File.WriteAllText(fx.PendingPath, PendingJson("writing", slice.ContributionId));

        (await fx.Store.ClearAsync(Built, CancellationToken.None)).ShouldBe(SnapshotStoreResult.Written);

        fx.FilesUnderFolder().ShouldBe(["cleared.json", "salt.json"]);
        fx.Fs.File.ReadAllText(fx.SaltPath).ShouldBe(saltBefore);
    }

    [Fact]
    public async Task Clear_RemovesNameRowsOfClearedSlices()
    {
        await ReadyAsync();
        fx.Gate.Given.Add(ConsentKinds.AgentNames);
        var slice = fx.Slice("a", Day(12, 20));
        await fx.UpsertAsync([slice], [new NameRecord(slice.ContributionId, NameKinds.Skill, "review", 1)]);
        fx.StoredNames("2026-12").ShouldNotBeEmpty();

        await fx.Store.ClearAsync(Built, CancellationToken.None);

        fx.StoredNames("2026-12").ShouldBeEmpty();
        fx.Fs.Directory.Exists(fx.NamesFolder).ShouldBeFalse();
        fx.Stored("2026-12").ShouldBeEmpty();
    }

    [Fact]
    public async Task Clear_KeepsALaterStoredWatermark()
    {
        await ReadyAsync();
        await fx.Store.ClearAsync(Built.AddHours(2), CancellationToken.None);

        await fx.Store.ClearAsync(Built, CancellationToken.None);

        (await fx.UpsertAsync([fx.Slice("a", Day(12, 20))], [], Built.AddHours(1))).ShouldBe(SnapshotStoreResult.BatchBuiltBeforeClear);
    }

    [Fact]
    public async Task DeleteNames_RemovesOnlyNamesFolder()
    {
        await ReadyAsync();
        fx.Gate.Given.Add(ConsentKinds.AgentNames);
        var slice = fx.Slice("a", Day(12, 20));
        await fx.UpsertAsync([slice], [new NameRecord(slice.ContributionId, NameKinds.Skill, "review", 1)]);

        await fx.Store.DeleteNamesAsync(CancellationToken.None);

        fx.Fs.Directory.Exists(fx.NamesFolder).ShouldBeFalse();
        fx.FilesUnderFolder().ShouldBe(["2026-12.jsonl", "index.json", "salt.json"]);
    }

    [Fact]
    public async Task DeleteHistory_RemovesFolderLockAndMarkers()
    {
        await ReadyAsync();
        fx.Gate.Given.Add(ConsentKinds.AgentNames);
        var slice = fx.Slice("a", Day(12, 20));
        await fx.UpsertAsync([slice], [new NameRecord(slice.ContributionId, NameKinds.Skill, "review", 1)]);
        await fx.Store.ClearAsync(Built, CancellationToken.None);
        fx.Fs.File.WriteAllText(fx.MarkerPath, "marker");
        var consents = fx.Fs.Path.Combine(fx.Root, "consents.json");
        fx.Fs.File.WriteAllText(consents, "{}");

        await fx.Store.DeleteHistoryAsync(CancellationToken.None);

        fx.Fs.Directory.Exists(fx.Folder).ShouldBeFalse();
        fx.Fs.File.Exists(fx.LockPath).ShouldBeFalse();
        fx.Fs.File.Exists(fx.MarkerPath).ShouldBeFalse();
        fx.Fs.File.Exists(consents).ShouldBeTrue();
    }

    [Fact]
    public async Task Store_WithoutConsent_CreatesNoFileOrFolder()
    {
        var row = new ContributionRecord
        {
            ContributionId = "id", Source = "claude", SessionId = "s1", Day = Day(12, 20), ProjectHash = "p", SaltId = "x", ReadKind = ReadKind.Complete, SchemaVersion = 1,
        };
        fx.Gate.Given.Clear();

        (await fx.UpsertAsync(row)).ShouldBe(SnapshotStoreResult.NoConsent);

        fx.Mock!.AllPaths.ShouldNotContain(p => p.Contains("snapshots", StringComparison.OrdinalIgnoreCase));
        fx.Fs.Directory.Exists(fx.Folder).ShouldBeFalse();
        fx.Fs.File.Exists(fx.LockPath).ShouldBeFalse();
    }

    [Fact]
    public async Task Store_WithoutSaltOrFolder_CreatesNoFolderWhileGiven()
    {
        // Consent is given but no grant created a salt: writing pauses, and no folder or lock appears.
        var row = new ContributionRecord
        {
            ContributionId = "id", Source = "claude", SessionId = "s1", Day = Day(12, 20), ProjectHash = "p", SaltId = "x", ReadKind = ReadKind.Complete, SchemaVersion = 1,
        };

        (await fx.UpsertAsync(row)).ShouldBe(SnapshotStoreResult.SaltMissing);

        fx.Fs.Directory.Exists(fx.Folder).ShouldBeFalse();
    }

    [Fact]
    public async Task Upsert_HistoryWithdrawalQueuedBeforeIt_NothingRecreated()
    {
        await ReadyAsync();
        var second = fx.Slice("b", Day(12, 21));
        Task? delete = null;
        Task<SnapshotStoreResult>? queued = null;
        fx.Hooked!.BeforeMove = (_, _) =>
        {
            if (queued is not null)
            {
                return;
            }

            // While the first write holds the store: a withdrawal arrives, then a write that was already past its consent check.
            delete = fx.Store.DeleteHistoryAsync(CancellationToken.None);
            queued = fx.UpsertAsync(second);
            fx.Gate.Given.Clear();
        };
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));

        await delete!;
        (await queued!).ShouldBe(SnapshotStoreResult.NoConsent);

        fx.Fs.Directory.Exists(fx.Folder).ShouldBeFalse();
        fx.Fs.File.Exists(fx.LockPath).ShouldBeFalse();
    }

    [Fact]
    public async Task Upsert_NamesWithdrawalQueuedBeforeIt_NoNameFileWritten()
    {
        await ReadyAsync();
        fx.Gate.Given.Add(ConsentKinds.AgentNames);
        var second = fx.Slice("b", Day(12, 21));
        Task? delete = null;
        Task<SnapshotStoreResult>? queued = null;
        fx.Hooked!.BeforeMove = (_, _) =>
        {
            if (queued is not null)
            {
                return;
            }

            delete = fx.Store.DeleteNamesAsync(CancellationToken.None);
            queued = fx.UpsertAsync([second], [new NameRecord(second.ContributionId, NameKinds.Skill, "review", 1)]);
            fx.Gate.Given.Remove(ConsentKinds.AgentNames);
        };
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));

        await delete!;
        (await queued!).ShouldBe(SnapshotStoreResult.Written);

        fx.Fs.Directory.Exists(fx.NamesFolder).ShouldBeFalse();
        fx.Stored("2026-12").Count.ShouldBe(2);
    }

    [Fact]
    public async Task DeleteNames_QueuedBehindHistoryWithdrawal_RecreatesNothing()
    {
        await ReadyAsync();
        fx.Gate.Given.Add(ConsentKinds.AgentNames);
        var slice = fx.Slice("a", Day(12, 20));
        Task? names = null;
        Task? delete = null;
        fx.Hooked!.BeforeMove = (source, _) =>
        {
            // The names folder exists once the first name file is being written.
            if (delete is not null || !source.StartsWith(fx.NamesFolder, StringComparison.Ordinal))
            {
                return;
            }

            delete = fx.Store.DeleteHistoryAsync(CancellationToken.None);
            names = fx.Store.DeleteNamesAsync(CancellationToken.None);
        };
        await fx.UpsertAsync([slice], [new NameRecord(slice.ContributionId, NameKinds.Skill, "review", 1)]);

        await delete!;
        await names!;

        fx.Fs.Directory.Exists(fx.Folder).ShouldBeFalse();
        fx.Fs.File.Exists(fx.LockPath).ShouldBeFalse();
    }

    [Fact]
    public async Task Clear_RootWithoutSnapshots_CreatesNothing()
    {
        (await fx.Store.ClearAsync(Built, CancellationToken.None)).ShouldBe(SnapshotStoreResult.Written);

        fx.Mock!.AllPaths.ShouldNotContain(p => p.Contains("snapshots", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Salt_FirstGrantAfterClearOnRootWithoutSnapshots_StillCreatesSalt()
    {
        await fx.Store.ClearAsync(Built, CancellationToken.None);

        await fx.GrantAsync();

        fx.Fs.File.Exists(fx.SaltPath).ShouldBeTrue();
    }

    [Fact]
    public async Task Clear_FolderCannotBeRestrictedAgain_StillDeletes()
    {
        await ReadyAsync();
        await fx.Store.ClearAsync(Built.AddHours(-1), CancellationToken.None);
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));
        var beforeClear = fx.Slice("b", Day(12, 20));
        fx.Fake.Succeeds = false;
        fx.NewStore();

        (await fx.Store.ClearAsync(Built, CancellationToken.None)).ShouldBe(SnapshotStoreResult.ClearedWithoutAccessRule);

        // Everything is deleted and the watermark is durable (the later time replaced the older one), whatever the access state.
        fx.FilesUnderFolder().ShouldBe(["cleared.json", "salt.json"]);

        // Once the rule works again, nothing built before the Clear comes back.
        fx.Fake.Succeeds = true;
        fx.NewStore();
        (await fx.UpsertAsync([beforeClear], [], Built.AddMinutes(-1))).ShouldBe(SnapshotStoreResult.BatchBuiltBeforeClear);
        fx.Stored("2026-12").ShouldBeEmpty();
    }

    [Fact]
    public async Task Upsert_SliceWithoutFileKey_RefusedNothingWritten()
    {
        await ReadyAsync();

        (await fx.UpsertAsync(fx.Slice("a", Day(12, 20)) with { FileKey = null })).ShouldBe(SnapshotStoreResult.SliceWithoutFileKey);

        fx.Fs.File.Exists(fx.MonthPath("2026-12")).ShouldBeFalse();
    }

    [Theory]
    [InlineData("2026-12.jsonl")]
    [InlineData("index.json")]
    [InlineData("cleared.json")]
    [InlineData("salt.json")]
    public async Task Salt_FirstGrantWithLeftoverFile_NoNewSalt(string leftover)
    {
        fx.Fs.Directory.CreateDirectory(fx.Folder);
        fx.Fs.File.WriteAllText(fx.Fs.Path.Combine(fx.Folder, leftover), "{}");

        var result = await fx.Store.CreateSaltForGrantAsync(new GrantFacts(false, false, false), CancellationToken.None);

        result.ShouldBe(GrantSaltResult.NotCreated);
        fx.Fs.File.Exists(fx.SaltPath).ShouldBe(leftover == "salt.json");
    }

    [Fact]
    public async Task Upsert_RecoveryWhileSaltLost_DeletesNothing()
    {
        await ReadyAsync();
        var stale = fx.Slice("f", Day(12, 31));
        var fresh = fx.Slice("g", Day(1, 1, 2027));
        await fx.UpsertAsync(stale, fresh);
        fx.Fs.File.WriteAllText(fx.PendingPath, PendingJson("deleting", stale.ContributionId));
        fx.Fs.File.Delete(fx.SaltPath);

        (await fx.UpsertAsync()).ShouldBe(SnapshotStoreResult.SaltMissing);

        fx.Stored("2026-12").Single().ContributionId.ShouldBe(stale.ContributionId);
        fx.Fs.File.Exists(fx.PendingPath).ShouldBeTrue();
    }

    [Fact]
    public async Task Upsert_ConsentOffWhileFolderExists_WritesAndCreatesNothing()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));
        fx.Fs.File.Delete(fx.LockPath);
        var next = fx.Slice("b", Day(12, 21));

        // The consent record changes after the fast path (step 1 of a withdrawal done, step 2 not yet): only the check inside the gate sees it.
        fx.Gate.UsageHistoryTrueCalls = 1;
        (await fx.UpsertAsync(next)).ShouldBe(SnapshotStoreResult.NoConsent);

        fx.Stored("2026-12").Count.ShouldBe(1);
        fx.Fs.File.Exists(fx.LockPath).ShouldBeFalse();
    }

    [Fact]
    public async Task Upsert_IncompleteReadRaisingValue_RowIsMarkedIncomplete()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 100));

        await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 150, read: ReadKind.Incomplete));

        var row = fx.Stored("2026-12").Single();
        row.InputTokens.ShouldBe(150);
        row.ReadKind.ShouldBe(ReadKind.Incomplete);
    }

    [Fact]
    public async Task Upsert_IncompleteReadChangingNothing_KeepsCompleteKind()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 100));

        await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 40, read: ReadKind.Incomplete));

        fx.Stored("2026-12").Single().ReadKind.ShouldBe(ReadKind.Complete);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Clear_FirstDataDeleteFails_BatchBuiltBeforeClearStillRefused(bool ruleWorks)
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));
        var beforeClear = fx.Slice("b", Day(12, 20));
        fx.Fake.Succeeds = ruleWorks;
        fx.NewStore();
        fx.Hooked!.BeforeDelete = path =>
        {
            if (!path.EndsWith(".tmp", StringComparison.Ordinal))
            {
                throw new IOException("The process was killed at the first delete.");
            }
        };

        await Should.ThrowAsync<IOException>(() => fx.Store.ClearAsync(Built, CancellationToken.None));

        // The watermark was durable before the first delete.
        fx.Hooked.BeforeDelete = null;
        fx.Fake.Succeeds = true;
        fx.NewStore();
        (await fx.UpsertAsync([beforeClear], [], Built.AddMinutes(-1))).ShouldBe(SnapshotStoreResult.BatchBuiltBeforeClear);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Clear_MoveToClearedJsonFails_RowAndIndexStillThere(bool ruleWorks)
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));
        fx.Fake.Succeeds = ruleWorks;
        fx.NewStore();
        fx.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination == fx.Fs.Path.Combine(fx.Folder, "cleared.json"))
            {
                throw new IOException("The process was killed while the watermark was written.");
            }
        };

        await Should.ThrowAsync<IOException>(() => fx.Store.ClearAsync(Built, CancellationToken.None));

        // Nothing is deleted before the watermark is durable.
        fx.Stored("2026-12").Count.ShouldBe(1);
        fx.Fs.File.Exists(fx.Fs.Path.Combine(fx.Folder, "index.json")).ShouldBeTrue();
    }

    [Fact]
    public async Task Store_BatchBuiltBeforeClear_NotWrittenAfterClear()
    {
        await ReadyAsync();
        await fx.Store.ClearAsync(Built, CancellationToken.None);
        var row = fx.Slice("a", Day(12, 20));

        (await fx.UpsertAsync([row], [], Built.AddMinutes(-1))).ShouldBe(SnapshotStoreResult.BatchBuiltBeforeClear);
        fx.Fs.File.Exists(fx.MonthPath("2026-12")).ShouldBeFalse();

        (await fx.UpsertAsync([row], [], Built.AddMinutes(1))).ShouldBe(SnapshotStoreResult.Written);
        fx.Stored("2026-12").Count.ShouldBe(1);
    }

    [Fact]
    public async Task Store_MonthIndexUnreadable_WritingPausedNothingDeleted()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));
        fx.Fs.File.Delete(fx.Fs.Path.Combine(fx.Folder, "index.json"));

        (await fx.UpsertAsync(fx.Slice("b", Day(12, 21)))).ShouldBe(SnapshotStoreResult.IndexUnreadable);

        fx.Stored("2026-12").Count.ShouldBe(1);
    }

    [Fact]
    public async Task Store_FolderCannotBeRestricted_NothingWrittenAndStateReported()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));
        fx.Fake.Succeeds = false;
        fx.NewStore();

        (await fx.UpsertAsync(fx.Slice("b", Day(12, 21)))).ShouldBe(SnapshotStoreResult.FolderNotRestricted);

        fx.Stored("2026-12").Count.ShouldBe(1);
    }

    internal static string PendingJson(string phase, params string[] staleIds) =>
        $$"""{"schemaVersion":1,"phase":"{{phase}}","staleIds":[{{string.Join(',', staleIds.Select(id => $"\"{id}\""))}}]}""";
}
