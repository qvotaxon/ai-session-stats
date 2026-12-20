using System;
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

/// <summary>The session-hold contract of ADR-0008 (amendment of #580): hold reasons, the journal, recovery and the readers.</summary>
public sealed class SnapshotStoreSessionTests
{
    private readonly StoreFixture fx = new();

    private async Task ReadyAsync(bool names = false)
    {
        await fx.GrantAsync();
        if (names)
        {
            fx.Gate.Given.Add(ConsentKinds.AgentNames);
        }
    }

    private static NameRecord Skill(ContributionRecord slice, int count) => new(slice.ContributionId, NameKinds.Skill, "review", count);

    private static HeldSession Held(string session, HoldReason reason) => new("claude", session, reason);

    private static CancellationToken Ct => CancellationToken.None;

    /// <summary>Makes the next write stop after the journal is durable and before any month file: the process was killed there.</summary>
    private async Task CrashAfterJournalAsync(params ContributionRecord[] rows)
    {
        fx.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination.EndsWith(".jsonl", StringComparison.Ordinal))
            {
                throw new IOException("The process was killed before a month file was written.");
            }
        };

        await Should.ThrowAsync<IOException>(() => fx.UpsertAsync(rows));
        fx.Hooked.BeforeMove = null;
        fx.Fs.File.Exists(fx.JournalPath).ShouldBeTrue();
    }

    [Fact]
    public async Task Upsert_KeptFileNotListed_HeldFileMissingStoredRowsUnchanged()
    {
        await ReadyAsync();
        var a = fx.Slice("a", Day(12, 20), tokens: 10);
        var b = fx.Slice("b", Day(12, 20), tokens: 20);
        await fx.UpsertAsync(a, b);

        var result = await fx.UpsertSessionsAsync([fx.Slice("a", Day(12, 20), tokens: 99)], [Read("s1", ReadKind.Complete, false, "a")]);

        result.Result.ShouldBe(SnapshotStoreResult.Written);
        result.Held.ShouldBe([Held("s1", HoldReason.FileMissing)]);
        fx.Stored("2026-12").OrderBy(r => r.InputTokens).Select(r => r.InputTokens).ShouldBe([10, 20]);
    }

    [Fact]
    public async Task Upsert_KeptFileWithoutSlicesNotListed_HeldFileMissing()
    {
        await ReadyAsync();
        var a = fx.Slice("a", Day(12, 20), tokens: 10);
        await fx.UpsertSessionsAsync([a], [Read("s1", ReadKind.Complete, false, "a", "empty")]);

        var result = await fx.UpsertSessionsAsync([fx.Slice("a", Day(12, 20), tokens: 99)], [Read("s1", ReadKind.Complete, false, "a")]);

        result.Held.ShouldBe([Held("s1", HoldReason.FileMissing)]);
        fx.Stored("2026-12").Single().InputTokens.ShouldBe(10);
    }

    [Fact]
    public async Task Index_KeepsFilesReadPerSessionIncludingFilesWithoutSlices()
    {
        await ReadyAsync();
        await fx.UpsertSessionsAsync([fx.Slice("a", Day(12, 20))], [Read("s1", ReadKind.Complete, false, "a", "empty")]);

        var index = fx.Fs.File.ReadAllText(fx.IndexPath);

        index.ShouldContain(ContributionId.FileGroupKey("claude", "s1", ContributionId.FileKey("a")));
        index.ShouldContain(ContributionId.FileGroupKey("claude", "s1", ContributionId.FileKey("empty")));
    }

    [Fact]
    public async Task Index_EntryHoldsSessionKey()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)), fx.Total(SessionTotalKinds.PremiumRequests, Day(12, 20), 3));

        fx.Fs.File.ReadAllText(fx.IndexPath).ShouldContain(ContributionId.SessionKey("claude", "s1"));
        fx.Fs.File.ReadAllText(fx.IndexPath).ShouldContain(ContributionId.SessionKey("copilot", "s1"));
    }

    [Fact]
    public async Task Upsert_PresentFileReadCompletelyWithNoSlices_StoredSlicesOfFileRemoved()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));

        var result = await fx.UpsertSessionsAsync([], [Read("s1", ReadKind.Complete, false, "a")]);

        result.Held.ShouldBeEmpty();
        fx.Stored("2026-12").ShouldBeEmpty();
    }

    [Fact]
    public async Task Upsert_OneSessionHeld_OtherSessionsWritten()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 10), fx.Slice("b", Day(12, 20), tokens: 20), fx.Slice("a", Day(12, 20), tokens: 5, session: "s2"));

        var result = await fx.UpsertSessionsAsync(
            [fx.Slice("a", Day(12, 20), tokens: 99), fx.Slice("a", Day(12, 20), tokens: 7, session: "s2")],
            [Read("s1", ReadKind.Complete, false, "a"), Read("s2", ReadKind.Complete, false, "a")]);

        result.Held.ShouldBe([Held("s1", HoldReason.FileMissing)]);
        fx.Stored("2026-12").Where(r => r.SessionId == "s1").Select(r => r.InputTokens).Order().ShouldBe([10, 20]);
        fx.Stored("2026-12").Single(r => r.SessionId == "s2").InputTokens.ShouldBe(7);
    }

    [Fact]
    public async Task Upsert_RowOfUnlistedSessionOrFile_RefusedNothingWritten()
    {
        await ReadyAsync();

        (await fx.UpsertSessionsAsync([fx.Slice("a", Day(12, 20))], [])).Result.ShouldBe(SnapshotStoreResult.SessionNotListed);
        (await fx.UpsertSessionsAsync([fx.Slice("a", Day(12, 20))], [Read("s1", ReadKind.Complete, false, "other")])).Result.ShouldBe(SnapshotStoreResult.SessionNotListed);

        fx.Fs.File.Exists(fx.MonthPath("2026-12")).ShouldBeFalse();
    }

    [Fact]
    public async Task Upsert_IncompleteDropsStoredSlice_HeldIncompleteWouldLower()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 10), fx.Slice("a", Day(12, 21), tokens: 10));

        var result = await fx.UpsertSessionsAsync([fx.Slice("a", Day(12, 21), tokens: 50)], [Read("s1", ReadKind.Incomplete, false, "a")]);

        result.Held.ShouldBe([Held("s1", HoldReason.IncompleteWouldLower)]);
        fx.Stored("2026-12").Select(r => r.InputTokens).ShouldBe([10L, 10L]);
    }

    [Fact]
    public async Task Upsert_IncompleteAnyFieldLower_HeldIncompleteWouldLower()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 10) with { OutputTokens = 500 });

        // Input is higher, output is lower (stored 500, read 450): one lower field holds the session.
        var result = await fx.UpsertSessionsAsync(
            [fx.Slice("a", Day(12, 20), tokens: 20, read: ReadKind.Incomplete) with { OutputTokens = 450 }],
            [Read("s1", ReadKind.Incomplete, false, "a")]);

        result.Held.ShouldBe([Held("s1", HoldReason.IncompleteWouldLower)]);
        var row = fx.Stored("2026-12").Single();
        (row.InputTokens, row.OutputTokens).ShouldBe((10, 500));
    }

    public static TheoryData<string> MeasureFields()
    {
        var data = new TheoryData<string>();
        foreach (var property in typeof(ContributionRecord).GetProperties())
        {
            if (property.PropertyType == typeof(long?) || property.PropertyType == typeof(decimal?) || property.PropertyType == typeof(double?))
            {
                data.Add(property.Name);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(MeasureFields))]
    public async Task Upsert_IncompleteAnyMeasureFieldLower_HeldIncompleteWouldLower(string field)
    {
        await ReadyAsync();
        var property = typeof(ContributionRecord).GetProperty(field)!;
        var stored = fx.Slice("a", Day(12, 20)) with { InputTokens = null };
        var withField = stored with { };
        property.SetValue(withField, Convert.ChangeType(10, Nullable.GetUnderlyingType(property.PropertyType)!, System.Globalization.CultureInfo.InvariantCulture));
        await fx.UpsertAsync(withField);

        // Every measure field of the record is compared: the read gives a lower value for this one only.
        var lower = stored with { ReadKind = ReadKind.Incomplete };
        property.SetValue(lower, Convert.ChangeType(9, Nullable.GetUnderlyingType(property.PropertyType)!, System.Globalization.CultureInfo.InvariantCulture));
        var result = await fx.UpsertSessionsAsync([lower], [Read("s1", ReadKind.Incomplete, false, "a")]);

        result.Held.ShouldBe([Held("s1", HoldReason.IncompleteWouldLower)]);
    }

    [Fact]
    public async Task Upsert_IncompleteStoredValueReadNull_HeldIncompleteWouldLower()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 10));

        var result = await fx.UpsertSessionsAsync(
            [fx.Slice("a", Day(12, 20), read: ReadKind.Incomplete) with { InputTokens = null }],
            [Read("s1", ReadKind.Incomplete, false, "a")]);

        result.Held.ShouldBe([Held("s1", HoldReason.IncompleteWouldLower)]);
        fx.Stored("2026-12").Single().InputTokens.ShouldBe(10);
    }

    [Fact]
    public async Task Upsert_IncompleteNameCountLower_HeldIncompleteWouldLower()
    {
        await ReadyAsync(names: true);
        var slice = fx.Slice("a", Day(12, 20), tokens: 10);
        await fx.UpsertAsync([slice], [Skill(slice, 3)]);

        var result = await fx.UpsertSessionsAsync(
            [slice with { ReadKind = ReadKind.Incomplete }],
            [Read("s1", ReadKind.Incomplete, false, "a")],
            [Skill(slice, 2)]);

        result.Held.ShouldBe([Held("s1", HoldReason.IncompleteWouldLower)]);
        fx.StoredNames("2026-12").Single().Count.ShouldBe(3);
    }

    [Fact]
    public async Task Upsert_IncompleteEveryFieldEqualOrHigher_Written()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 10));

        // A stored null against a value is not lower, and an equal value is not lower.
        var result = await fx.UpsertSessionsAsync(
            [fx.Slice("a", Day(12, 20), tokens: 10, read: ReadKind.Incomplete) with { OutputTokens = 5 }],
            [Read("s1", ReadKind.Incomplete, false, "a")]);

        result.Held.ShouldBeEmpty();
        fx.Stored("2026-12").Single().OutputTokens.ShouldBe(5);
    }

    [Fact]
    public async Task Upsert_ContinuationOnlyNotSuperset_HeldNotContinuation()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 10), fx.Slice("a", Day(12, 21), tokens: 10));

        var result = await fx.UpsertSessionsAsync([fx.Slice("a", Day(12, 20), tokens: 10)], [Read("s1", ReadKind.Complete, true, "a")]);

        result.Held.ShouldBe([Held("s1", HoldReason.NotContinuation)]);
        fx.Stored("2026-12").Count.ShouldBe(2);
    }

    [Fact]
    public async Task Upsert_ContinuationOnlySuperset_Written()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 10));

        var result = await fx.UpsertSessionsAsync(
            [fx.Slice("a", Day(12, 20), tokens: 15), fx.Slice("a", Day(12, 21), tokens: 1)],
            [Read("s1", ReadKind.Complete, true, "a")]);

        result.Held.ShouldBeEmpty();
        fx.Stored("2026-12").Sum(r => r.InputTokens).ShouldBe(16);
    }

    [Fact]
    public async Task Upsert_StaleSliceWithNamesWhileNamesOff_HeldNamesKept()
    {
        await ReadyAsync(names: true);
        var old = fx.Slice("f", Day(12, 20), tokens: 10);
        await fx.UpsertAsync([old], [Skill(old, 2)]);
        fx.Gate.Given.Remove(ConsentKinds.AgentNames);

        // The same file read again with its slice on another day: the old slice would be removed, and its names cannot be rewritten.
        var result = await fx.UpsertSessionsAsync([fx.Slice("f", Day(12, 21), tokens: 10)], [Read("s1", ReadKind.Complete, false, "f")]);

        result.Held.ShouldBe([Held("s1", HoldReason.NamesKept)]);
        fx.Stored("2026-12").Single().Day.ShouldBe(Day(12, 20));
        fx.StoredNames("2026-12").Single().Count.ShouldBe(2);
    }

    [Fact]
    public async Task Upsert_IncompleteNamesOff_NameCountsNotCompared()
    {
        await ReadyAsync(names: true);
        var slice = fx.Slice("a", Day(12, 20), tokens: 10);
        await fx.UpsertAsync([slice], [Skill(slice, 3)]);
        fx.Gate.Given.Remove(ConsentKinds.AgentNames);

        var result = await fx.UpsertSessionsAsync(
            [slice with { ReadKind = ReadKind.Incomplete, InputTokens = 12 }], [Read("s1", ReadKind.Incomplete, false, "a")]);

        result.Held.ShouldBeEmpty();
        fx.Stored("2026-12").Single().InputTokens.ShouldBe(12);
    }

    [Fact]
    public async Task Upsert_ContinuationOnlyNamesOff_MetricFieldsOnly()
    {
        await ReadyAsync(names: true);
        var slice = fx.Slice("a", Day(12, 20), tokens: 10);
        await fx.UpsertAsync([slice], [Skill(slice, 3)]);
        fx.Gate.Given.Remove(ConsentKinds.AgentNames);

        var result = await fx.UpsertSessionsAsync([slice with { InputTokens = 11 }], [Read("s1", ReadKind.Complete, true, "a")]);

        result.Held.ShouldBeEmpty();
        fx.Stored("2026-12").Single().InputTokens.ShouldBe(11);
    }

    [Fact]
    public async Task Upsert_NamesOff_StoredNameRowsUntouched()
    {
        await ReadyAsync(names: true);
        var slice = fx.Slice("a", Day(12, 20), tokens: 10);
        await fx.UpsertAsync([slice], [Skill(slice, 3)]);
        fx.Gate.Given.Remove(ConsentKinds.AgentNames);
        var before = fx.Fs.File.ReadAllText(fx.NamesPath("2026-12"));

        await fx.UpsertAsync(slice with { InputTokens = 40 });

        fx.Stored("2026-12").Single().InputTokens.ShouldBe(40);
        fx.Fs.File.ReadAllText(fx.NamesPath("2026-12")).ShouldBe(before);
    }

    [Fact]
    public async Task Journal_NamesOff_NoNamePartNoNameRowDeleted()
    {
        await ReadyAsync(names: true);
        var slice = fx.Slice("a", Day(12, 20), tokens: 10);
        await fx.UpsertAsync([slice], [Skill(slice, 3)]);
        fx.Gate.Given.Remove(ConsentKinds.AgentNames);

        await CrashAfterJournalAsync(slice with { InputTokens = 40 });

        fx.Fs.File.ReadAllText(fx.JournalPath).ShouldNotContain("\"names\"");
        fx.NewStore();
        (await fx.Store.RecoverAsync(Ct)).ShouldBe(SnapshotStoreResult.Written);
        fx.Stored("2026-12").Single().InputTokens.ShouldBe(40);
        fx.StoredNames("2026-12").Single().Count.ShouldBe(3);
    }

    [Fact]
    public async Task Upsert_SessionTotal_NotInFileReplacement()
    {
        await ReadyAsync();
        var total = fx.Total(SessionTotalKinds.PremiumRequests, Day(12, 20), 5);
        await fx.UpsertSessionsAsync([total], [new SessionRead("copilot", "s1", false, [new FileRead(ContributionId.MainFileKey, ReadKind.Complete)])]);

        // A complete read of the file whose batch holds no total: the total is not a slice of the file, so it stays.
        var result = await fx.UpsertSessionsAsync([], [new SessionRead("copilot", "s1", false, [new FileRead(ContributionId.MainFileKey, ReadKind.Complete)])]);

        result.Held.ShouldBeEmpty();
        fx.Stored("2026-12").Single().ContributionId.ShouldBe(total.ContributionId);
    }

    [Fact]
    public async Task Upsert_FileMissingAndIncompleteWouldLower_ReasonFileMissing()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 10), fx.Slice("b", Day(12, 20), tokens: 10));

        var result = await fx.UpsertSessionsAsync([fx.Slice("a", Day(12, 20), tokens: 1, read: ReadKind.Incomplete)], [Read("s1", ReadKind.Incomplete, false, "a")]);

        result.Held.Single().Reason.ShouldBe(HoldReason.FileMissing);
    }

    [Fact]
    public async Task Upsert_IncompleteWouldLowerAndNotContinuation_ReasonIncompleteWouldLower()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 10));

        var result = await fx.UpsertSessionsAsync([fx.Slice("a", Day(12, 20), tokens: 1, read: ReadKind.Incomplete)], [Read("s1", ReadKind.Incomplete, true, "a")]);

        result.Held.Single().Reason.ShouldBe(HoldReason.IncompleteWouldLower);
    }

    [Fact]
    public async Task Upsert_NotContinuationAndNamesKept_ReasonNotContinuation()
    {
        await ReadyAsync(names: true);
        var old = fx.Slice("f", Day(12, 20), tokens: 10);
        await fx.UpsertAsync([old], [Skill(old, 2)]);
        fx.Gate.Given.Remove(ConsentKinds.AgentNames);

        var result = await fx.UpsertSessionsAsync([fx.Slice("f", Day(12, 21), tokens: 10)], [Read("s1", ReadKind.Complete, true, "f")]);

        result.Held.Single().Reason.ShouldBe(HoldReason.NotContinuation);
    }

    [Fact]
    public async Task Index_MissingWithMonthFiles_IndexUnreadableNothingDeleted()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));
        fx.Fs.File.Delete(fx.IndexPath);

        (await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 50))).ShouldBe(SnapshotStoreResult.IndexUnreadable);
        (await fx.Store.RecoverAsync(Ct)).ShouldBe(SnapshotStoreResult.IndexUnreadable);

        fx.Stored("2026-12").Single().InputTokens.ShouldBe(10);
    }

    [Fact]
    public async Task Index_EntryWithoutRow_RemovedAtStartAfterRollForward()
    {
        await ReadyAsync();
        var a = fx.Slice("a", Day(12, 20));
        await fx.UpsertAsync(a);
        fx.Fs.File.Delete(fx.MonthPath("2026-12"));
        fx.NewStore();

        (await fx.Store.RecoverAsync(Ct)).ShouldBe(SnapshotStoreResult.Written);

        fx.Fs.File.ReadAllText(fx.IndexPath).ShouldNotContain(a.ContributionId);
    }

    [Fact]
    public async Task Index_EntryWithoutRow_KeptWhileNotGiven()
    {
        await ReadyAsync();
        var a = fx.Slice("a", Day(12, 20));
        await fx.UpsertAsync(a);
        fx.Fs.File.Delete(fx.MonthPath("2026-12"));
        fx.Gate.Given.Remove(ConsentKinds.UsageHistory);

        (await fx.Store.RecoverAsync(Ct)).ShouldBe(SnapshotStoreResult.NoConsent);

        fx.Fs.File.ReadAllText(fx.IndexPath).ShouldContain(a.ContributionId);
    }

    [Fact]
    public async Task Index_EntryWithoutRow_KeptWhilePaused()
    {
        await ReadyAsync();
        var a = fx.Slice("a", Day(12, 20));
        await fx.UpsertAsync(a);
        fx.Fs.File.Delete(fx.MonthPath("2026-12"));
        fx.Fs.File.Delete(fx.SaltPath);

        (await fx.Store.RecoverAsync(Ct)).ShouldBe(SnapshotStoreResult.SaltMissing);

        fx.Fs.File.ReadAllText(fx.IndexPath).ShouldContain(a.ContributionId);
    }

    [Fact]
    public async Task Index_EntryForRowOnlyInJournal_KeptAndRolledForward()
    {
        await ReadyAsync();
        var a = fx.Slice("a", Day(12, 20));
        await CrashAfterJournalAsync(a);
        fx.Stored("2026-12").ShouldBeEmpty();
        fx.NewStore();

        (await fx.Store.RecoverAsync(Ct)).ShouldBe(SnapshotStoreResult.Written);

        fx.Stored("2026-12").Single().ContributionId.ShouldBe(a.ContributionId);
        fx.Fs.File.ReadAllText(fx.IndexPath).ShouldContain(a.ContributionId);
        fx.Fs.File.Exists(fx.JournalPath).ShouldBeFalse();
    }

    [Fact]
    public async Task Recovery_SaltLost_JournalKeptNotRolledForward()
    {
        await ReadyAsync();
        await CrashAfterJournalAsync(fx.Slice("a", Day(12, 20)));
        fx.Fs.File.Delete(fx.SaltPath);
        fx.NewStore();

        (await fx.Store.RecoverAsync(Ct)).ShouldBe(SnapshotStoreResult.SaltMissing);

        fx.Fs.File.Exists(fx.JournalPath).ShouldBeTrue();
        fx.Stored("2026-12").ShouldBeEmpty();
    }

    [Fact]
    public async Task Recovery_IndexMissingWithMonthFiles_JournalKeptNothingDeleted()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));
        await CrashAfterJournalAsync(fx.Slice("b", Day(12, 21), session: "s2"));
        fx.Fs.File.Delete(fx.IndexPath);
        fx.NewStore();

        (await fx.Store.RecoverAsync(Ct)).ShouldBe(SnapshotStoreResult.IndexUnreadable);

        fx.Fs.File.Exists(fx.JournalPath).ShouldBeTrue();
        fx.Stored("2026-12").Single().InputTokens.ShouldBe(10);
    }

    [Fact]
    public async Task Recovery_PauseEnds_RolledForwardBeforeFirstWrite()
    {
        await ReadyAsync();
        var a = fx.Slice("a", Day(12, 20));
        await CrashAfterJournalAsync(a);
        var salt = fx.Fs.File.ReadAllText(fx.SaltPath);
        fx.Fs.File.Delete(fx.SaltPath);
        (await fx.UpsertAsync(fx.Slice("b", Day(12, 21), session: "s2"))).ShouldBe(SnapshotStoreResult.SaltMissing);
        fx.Fs.File.Exists(fx.JournalPath).ShouldBeTrue();

        fx.Fs.File.WriteAllText(fx.SaltPath, salt);
        (await fx.UpsertAsync(fx.Slice("b", Day(12, 21), session: "s2"))).ShouldBe(SnapshotStoreResult.Written);

        fx.Stored("2026-12").Select(r => r.ContributionId).ShouldContain(a.ContributionId);
        fx.Stored("2026-12").Count.ShouldBe(2);
        fx.Fs.File.Exists(fx.JournalPath).ShouldBeFalse();
    }

    [Fact]
    public async Task Recovery_ConsentGivenLater_RolledForwardBeforeFirstWrite()
    {
        await ReadyAsync();
        var a = fx.Slice("a", Day(12, 20));
        await CrashAfterJournalAsync(a);
        fx.Gate.Given.Remove(ConsentKinds.UsageHistory);
        (await fx.UpsertAsync(fx.Slice("b", Day(12, 21), session: "s2"))).ShouldBe(SnapshotStoreResult.NoConsent);
        fx.Fs.File.Exists(fx.JournalPath).ShouldBeTrue();

        fx.Gate.Given.Add(ConsentKinds.UsageHistory);
        await fx.UpsertAsync(fx.Slice("b", Day(12, 21), session: "s2"));

        fx.Stored("2026-12").Count.ShouldBe(2);
        fx.Fs.File.Exists(fx.JournalPath).ShouldBeFalse();
    }

    [Fact]
    public async Task Journal_NotRolledForwardOutsideGiven()
    {
        await ReadyAsync();
        await CrashAfterJournalAsync(fx.Slice("a", Day(12, 20)));
        fx.Gate.Given.Remove(ConsentKinds.UsageHistory);

        (await fx.Store.RecoverAsync(Ct)).ShouldBe(SnapshotStoreResult.NoConsent);

        fx.Fs.File.Exists(fx.JournalPath).ShouldBeTrue();
        fx.Stored("2026-12").ShouldBeEmpty();
    }

    [Fact]
    public async Task Journal_Present_UpsertBlockedUntilRolledForward()
    {
        await ReadyAsync();
        var a = fx.Slice("a", Day(12, 20));
        await CrashAfterJournalAsync(a);

        // The next write completes the journal first: both rows are there afterwards, and no journal.
        await fx.UpsertAsync(fx.Slice("b", Day(12, 21), session: "s2"));

        fx.Stored("2026-12").Select(r => r.ContributionId).ShouldContain(a.ContributionId);
        fx.Fs.File.Exists(fx.JournalPath).ShouldBeFalse();
    }

    [Fact]
    public async Task Journal_NameAfterImagesSkippedWhileNamesNotGiven()
    {
        await ReadyAsync(names: true);
        var slice = fx.Slice("a", Day(12, 20));
        fx.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination.EndsWith(".jsonl", StringComparison.Ordinal))
            {
                throw new IOException("The process was killed before a month file was written.");
            }
        };
        await Should.ThrowAsync<IOException>(() => fx.UpsertAsync([slice], [Skill(slice, 4)]));
        fx.Hooked.BeforeMove = null;
        fx.Fs.File.ReadAllText(fx.JournalPath).ShouldContain("\"names\"");
        fx.Gate.Given.Remove(ConsentKinds.AgentNames);
        fx.NewStore();

        (await fx.Store.RecoverAsync(Ct)).ShouldBe(SnapshotStoreResult.Written);

        fx.Stored("2026-12").Count.ShouldBe(1);
        fx.StoredNames("2026-12").ShouldBeEmpty();
    }

    [Fact]
    public async Task Journal_Unreadable_JournalUnreadableNothingDeleted()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));
        fx.Fs.File.WriteAllText(fx.JournalPath, "not json");

        (await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 50))).ShouldBe(SnapshotStoreResult.JournalUnreadable);
        (await fx.Store.RecoverAsync(Ct)).ShouldBe(SnapshotStoreResult.JournalUnreadable);

        fx.Fs.File.ReadAllText(fx.JournalPath).ShouldBe("not json");
        fx.Stored("2026-12").Single().InputTokens.ShouldBe(10);
    }

    [Fact]
    public async Task Read_JournalPresent_OverlaidRowsReturned()
    {
        await ReadyAsync(names: true);
        var stored = fx.Slice("a", Day(12, 20), tokens: 10);
        await fx.UpsertAsync(stored);
        var fresh = fx.Slice("b", Day(12, 21), tokens: 7);
        fx.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination.EndsWith(".jsonl", StringComparison.Ordinal))
            {
                throw new IOException("The process was killed before a month file was written.");
            }
        };
        await Should.ThrowAsync<IOException>(() => fx.UpsertAsync([fresh, stored with { InputTokens = 30 }], [Skill(fresh, 2)]));
        fx.Hooked.BeforeMove = null;

        var read = await fx.Store.ReadAsync(Ct);

        read.Health.ShouldBe(SnapshotHealth.Ok);
        read.Rows.Select(r => r.InputTokens).Order().ShouldBe([7L, 30L]);
        read.Names.Single().Count.ShouldBe(2);
        fx.Stored("2026-12").Single().InputTokens.ShouldBe(10);
    }

    [Fact]
    public async Task Read_PausedWithReadableJournal_OverlaidRowsReturned()
    {
        await ReadyAsync();
        await CrashAfterJournalAsync(fx.Slice("a", Day(12, 20)));
        fx.Fs.File.Delete(fx.SaltPath);

        var read = await fx.Store.ReadAsync(Ct);

        read.Rows.Count.ShouldBe(1);
        read.Health.ShouldBe(SnapshotHealth.Ok);
    }

    [Fact]
    public async Task Read_JournalUnreadableOrIndexMissing_HealthSaysSo()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));
        fx.Fs.File.WriteAllText(fx.JournalPath, "not json");
        (await fx.Store.ReadAsync(Ct)).Health.ShouldBe(SnapshotHealth.JournalUnreadable);

        fx.Fs.File.Delete(fx.JournalPath);
        fx.Fs.File.Delete(fx.IndexPath);
        var read = await fx.Store.ReadAsync(Ct);
        read.Health.ShouldBe(SnapshotHealth.IndexUnreadable);
        read.Rows.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Read_NothingStored_CreatesNothing()
    {
        var read = await fx.Store.ReadAsync(Ct);

        read.Rows.ShouldBeEmpty();
        read.Health.ShouldBe(SnapshotHealth.Ok);
        fx.Fs.Directory.Exists(fx.Folder).ShouldBeFalse();
        fx.Fs.File.Exists(fx.LockPath).ShouldBeFalse();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Journal_CrashBetweenTwoMonthFiles_RolledForwardNoDoubleCount(int crashAtMove)
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("f", Day(12, 31), tokens: 30), fx.Slice("g", Day(12, 31), tokens: 5));
        var moves = 0;
        fx.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination.EndsWith(".jsonl", StringComparison.Ordinal) && moves++ == crashAtMove)
            {
                throw new IOException("The process was killed between two month files.");
            }
        };

        // File f moves from December into January; file g changes within December. Two month files are written.
        await Should.ThrowAsync<IOException>(() => fx.UpsertSessionsAsync(
            [fx.Slice("f", Day(1, 1, 2027), tokens: 30), fx.Slice("g", Day(12, 31), tokens: 6)],
            [Read("s1", ReadKind.Complete, false, "f", "g")]));
        fx.Hooked.BeforeMove = null;
        fx.NewStore();
        (await fx.Store.RecoverAsync(Ct)).ShouldBe(SnapshotStoreResult.Written);

        fx.Stored("2026-12").Select(r => r.InputTokens).ShouldBe([6L]);
        fx.Stored("2027-01").Select(r => r.InputTokens).ShouldBe([30L]);
        fx.Fs.File.Exists(fx.JournalPath).ShouldBeFalse();
    }

    [Fact]
    public async Task Journal_CrashDuringDayChangeAcrossMonths_NoLossNoDoubleCount()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("f", Day(12, 31), tokens: 30));
        fx.Hooked!.BeforeDelete = path =>
        {
            if (path == fx.MonthPath("2026-12"))
            {
                throw new IOException("The process was killed while the emptied month file was deleted.");
            }
        };

        await Should.ThrowAsync<IOException>(() => fx.UpsertAsync(fx.Slice("f", Day(1, 1, 2027), tokens: 30)));
        fx.Hooked.BeforeDelete = null;

        // Before recovery the partial write is not visible to a reader: the journal is laid over the files.
        (await fx.Store.ReadAsync(Ct)).Rows.Select(r => r.Day).ShouldBe([Day(1, 1, 2027)]);
        fx.NewStore();
        await fx.Store.RecoverAsync(Ct);

        fx.Stored("2026-12").ShouldBeEmpty();
        fx.Stored("2027-01").Single().InputTokens.ShouldBe(30);
    }

    [Fact]
    public async Task Index_AfterDayChangeAcrossMonths_DeletedEntryRemovedAndIncompleteReadWritten()
    {
        await ReadyAsync();
        var old = fx.Slice("f", Day(12, 31), tokens: 30);
        var fresh = fx.Slice("f", Day(1, 1, 2027), tokens: 30);
        await fx.UpsertAsync(old);
        await fx.UpsertAsync(fresh);

        // Step 4 of the write: the index no longer holds the slice that the day change deleted.
        var index = fx.Fs.File.ReadAllText(fx.IndexPath);
        index.ShouldNotContain(old.ContributionId);
        index.ShouldContain(fresh.ContributionId);

        // So a later incomplete read of the same file is written, not held for a slice that is gone.
        var result = await fx.UpsertSessionsAsync([fresh with { ReadKind = ReadKind.Incomplete, InputTokens = 31 }], [Read("s1", ReadKind.Incomplete, false, "f")]);
        result.Held.ShouldBeEmpty();
        fx.Stored("2027-01").Single().InputTokens.ShouldBe(31);
    }

    [Fact]
    public async Task Journal_CrashAfterJournalBeforeMonthFiles_RolledForward()
    {
        await ReadyAsync();
        var a = fx.Slice("a", Day(12, 20), tokens: 12);
        await CrashAfterJournalAsync(a);
        fx.Stored("2026-12").ShouldBeEmpty();
        fx.NewStore();

        (await fx.Store.RecoverAsync(Ct)).ShouldBe(SnapshotStoreResult.Written);

        fx.Stored("2026-12").Single().InputTokens.ShouldBe(12);
        fx.Fs.File.Exists(fx.JournalPath).ShouldBeFalse();
    }

    [Fact]
    public async Task Upsert_FileReadKindCompleteRowKindIncomplete_FileKindDecides()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 100));

        // The file was read completely, so its lower value replaces the stored one, whatever the row says.
        var result = await fx.UpsertSessionsAsync([fx.Slice("a", Day(12, 20), tokens: 40, read: ReadKind.Incomplete)], [Read("s1", ReadKind.Complete, false, "a")]);

        result.Held.ShouldBeEmpty();
        var row = fx.Stored("2026-12").Single();
        (row.InputTokens, row.ReadKind).ShouldBe((40, ReadKind.Complete));
    }

    [Fact]
    public async Task Upsert_FileReadKindIncompleteRowKindComplete_FileKindDecides()
    {
        await ReadyAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 100));

        // The file was read incompletely: the raised value is written as an incomplete row, whatever the row says.
        var result = await fx.UpsertSessionsAsync([fx.Slice("a", Day(12, 20), tokens: 150)], [Read("s1", ReadKind.Incomplete, false, "a")]);

        result.Held.ShouldBeEmpty();
        var row = fx.Stored("2026-12").Single();
        (row.InputTokens, row.ReadKind).ShouldBe((150, ReadKind.Incomplete));
    }

    [Fact]
    public async Task Read_NamesNotGiven_JournalNamePartsNotOverlaid()
    {
        await ReadyAsync(names: true);
        var slice = fx.Slice("a", Day(12, 20));
        fx.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination.EndsWith(".jsonl", StringComparison.Ordinal))
            {
                throw new IOException("The process was killed before a month file was written.");
            }
        };
        await Should.ThrowAsync<IOException>(() => fx.UpsertAsync([slice], [Skill(slice, 4)]));
        fx.Hooked.BeforeMove = null;
        (await fx.Store.ReadAsync(Ct)).Names.Count.ShouldBe(1);
        fx.Gate.Given.Remove(ConsentKinds.AgentNames);

        var read = await fx.Store.ReadAsync(Ct);

        read.Rows.Count.ShouldBe(1);
        read.Names.ShouldBeEmpty();
    }

    /// <summary>A write with a name part, stopped after its journal: the journal holds a metric part and a name part.</summary>
    private async Task<ContributionRecord> CrashWithNamePartAsync()
    {
        var slice = fx.Slice("a", Day(12, 20));
        fx.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination.EndsWith(".jsonl", StringComparison.Ordinal))
            {
                throw new IOException("The process was killed before a month file was written.");
            }
        };
        await Should.ThrowAsync<IOException>(() => fx.UpsertAsync([slice], [Skill(slice, 4)]));
        fx.Hooked.BeforeMove = null;
        return slice;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeleteNames_JournalStillUnreadable_JournalDeletedNoNameRowReadable(bool ioFailure)
    {
        await ReadyAsync(names: true);
        var stored = fx.Slice("b", Day(12, 19), session: "s2");
        await fx.UpsertAsync([stored], [Skill(stored, 2)]);
        await CrashWithNamePartAsync();
        var path = fx.JournalPath;
        if (ioFailure)
        {
            fx.Hooked!.BeforeReadAllText = p =>
            {
                if (p == path)
                {
                    throw new IOException("The journal is locked by another process.");
                }
            };
        }
        else
        {
            fx.Fs.File.WriteAllText(path, "not json");
        }

        fx.Gate.Given.Remove(ConsentKinds.AgentNames);
        await fx.Store.DeleteNamesAsync(Ct);
        fx.Hooked!.BeforeReadAllText = null;

        fx.Fs.File.Exists(path).ShouldBeFalse();
        fx.Fs.Directory.Exists(fx.NamesFolder).ShouldBeFalse();
        var read = await fx.Store.ReadAsync(Ct);
        read.Names.ShouldBeEmpty();
        read.Rows.Select(r => r.SessionId).ShouldBe(["s2"]);
    }

    [Fact]
    public async Task DeleteNames_JournalTempLeftBehindByKilledWrite_DeletedWithTheNames()
    {
        await ReadyAsync(names: true);
        var stored = fx.Slice("b", Day(12, 19), session: "s2");
        await fx.UpsertAsync([stored], [Skill(stored, 2)]);
        var slice = fx.Slice("a", Day(12, 20));
        fx.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination == fx.JournalPath)
            {
                throw new IOException("The process was killed before the journal was moved into place.");
            }
        };
        await Should.ThrowAsync<IOException>(() => fx.UpsertAsync([slice], [Skill(slice, 4)]));
        fx.Hooked.BeforeMove = null;
        var temp = fx.JournalPath + ".tmp";
        fx.Fs.File.ReadAllText(temp).ShouldContain("review");
        fx.Gate.Given.Remove(ConsentKinds.AgentNames);

        await fx.Store.DeleteNamesAsync(Ct);

        fx.Fs.File.Exists(temp).ShouldBeFalse();
        fx.Fs.Directory.Exists(fx.NamesFolder).ShouldBeFalse();
    }

    [Fact]
    public async Task DeleteNames_DeleteOfUnreadableJournalFails_Throws()
    {
        await ReadyAsync(names: true);
        await CrashWithNamePartAsync();
        fx.Fs.File.WriteAllText(fx.JournalPath, "not json");
        fx.Hooked!.BeforeDelete = path =>
        {
            if (path == fx.JournalPath)
            {
                throw new IOException("The journal cannot be deleted.");
            }
        };

        await Should.ThrowAsync<IOException>(() => fx.Store.DeleteNamesAsync(Ct));

        fx.Fs.File.Exists(fx.JournalPath).ShouldBeTrue();
    }

    [Fact]
    public async Task DeleteNames_DeleteOfJournalTempFails_Throws()
    {
        await ReadyAsync(names: true);
        var temp = fx.JournalPath + ".tmp";
        fx.Fs.File.WriteAllText(temp, "name parts");
        fx.Hooked!.BeforeDelete = path =>
        {
            if (path == temp)
            {
                throw new IOException("The temp file cannot be deleted.");
            }
        };

        await Should.ThrowAsync<IOException>(() => fx.Store.DeleteNamesAsync(Ct));

        fx.Fs.File.Exists(temp).ShouldBeTrue();
    }

    [Fact]
    public async Task DeleteNames_TransientReadFailureClearsOnRetry_OnlyNamePartsStripped()
    {
        await ReadyAsync(names: true);
        var slice = await CrashWithNamePartAsync();
        var failures = 0;
        fx.Hooked!.BeforeReadAllText = p =>
        {
            if (p == fx.JournalPath && failures++ == 0)
            {
                throw new IOException("The journal is locked by another process for a moment.");
            }
        };

        fx.Gate.Given.Remove(ConsentKinds.AgentNames);
        await fx.Store.DeleteNamesAsync(Ct);
        fx.Hooked.BeforeReadAllText = null;

        var journal = fx.Fs.File.ReadAllText(fx.JournalPath);
        journal.ShouldNotContain("\"names\"");
        journal.ShouldContain(slice.ContributionId);
        (await fx.Store.ReadAsync(Ct)).Rows.Single().ContributionId.ShouldBe(slice.ContributionId);
    }

    [Fact]
    public async Task Upsert_Written_LeavesNoJournalAndNoReplaceMarker()
    {
        await ReadyAsync();

        await fx.UpsertAsync(fx.Slice("f", Day(12, 31)));
        await fx.UpsertAsync(fx.Slice("f", Day(1, 1, 2027)));

        fx.FilesUnderFolder().ShouldNotContain(f => f.Contains("pending", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeleteNames_RemovesNamesFolderAndJournalNameParts()
    {
        await ReadyAsync(names: true);
        var slice = fx.Slice("a", Day(12, 20));
        fx.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination.EndsWith(".jsonl", StringComparison.Ordinal))
            {
                throw new IOException("The process was killed before a month file was written.");
            }
        };
        await Should.ThrowAsync<IOException>(() => fx.UpsertAsync([slice], [Skill(slice, 4)]));
        fx.Hooked.BeforeMove = null;
        fx.Fs.File.ReadAllText(fx.JournalPath).ShouldContain("\"names\"");

        await fx.Store.DeleteNamesAsync(Ct);

        var journal = fx.Fs.File.ReadAllText(fx.JournalPath);
        journal.ShouldNotContain("\"names\"");
        journal.ShouldContain(slice.ContributionId);
        fx.Fs.Directory.Exists(fx.NamesFolder).ShouldBeFalse();
    }
}
