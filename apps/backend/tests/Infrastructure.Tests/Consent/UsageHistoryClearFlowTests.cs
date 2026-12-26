using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Snapshots;
using SessionInsights.Infrastructure.Tests.Snapshots;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.ClaudeTranscriptRows;
using static SessionInsights.Infrastructure.Tests.Consent.ConsentFixture;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>The user's Clear at runtime (issue #552, step 2): marker, two watermark copies, deletes, marker delete, under one store hold.</summary>
public sealed class UsageHistoryClearFlowTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    /// <summary>The clock reading of the Clear: 0.1234 ms past the second, so that the ceiling to the millisecond shows.</summary>
    internal static readonly DateTimeOffset Reading = new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero).AddTicks(1234);

    internal static readonly DateTimeOffset Ceiled = new(2026, 12, 22, 10, 0, 0, 1, TimeSpan.Zero);

    internal sealed class FixedClock(DateTimeOffset at) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => at;
    }

    internal static DateTimeOffset ParseTime(string text) =>
        DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    internal static DateTimeOffset? ClearedAtOfConsents(ConsentFixture f) =>
        JsonNode.Parse(f.ReadConsents())!["kinds"]![ConsentKinds.UsageHistory]?["clearedAt"] is { } node ? ParseTime((string)node!) : null;

    internal static DateTimeOffset ClearedJson(ConsentFixture f) =>
        ParseTime((string)JsonNode.Parse(f.Fs.File.ReadAllText(f.Fs.Path.Combine(f.Folder, "cleared.json")))!["clearedAt"]!);

    internal static string ClearedJsonPath(ConsentFixture f) => f.Fs.Path.Combine(f.Folder, "cleared.json");

    internal static async Task<ContributionRecord> StoreRowAsync(ConsentFixture f, bool withNames = false, string session = "s1")
    {
        var slice = await f.SliceAsync(session);
        ContributionRecord[] rows = [slice];
        IReadOnlyList<NameRecord> names = withNames ? [new NameRecord(slice.ContributionId, NameKinds.Skill, "review", 1)] : [];
        var result = await Task.Run(() => f.Snapshots.UpsertAsync(rows, names, StoreFixture.SessionsOf(rows), StoreFixture.Built, Ct));
        result.Result.ShouldBe(SnapshotStoreResult.Written);
        return slice;
    }

    internal static bool UnderFolder(ConsentFixture f, string path) =>
        path.StartsWith(f.Folder + f.Fs.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    [Fact]
    public async Task Clear_DeletesRowsIndexAndNames_KeepsSaltClearedJsonAndNamesConsent()
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        await StoreRowAsync(f, withNames: true);
        f.WriteFolder("write-pending.json.tmp", "x");
        f.WriteFolder("write-pending.json", "{}");
        var saltBefore = f.Fs.File.ReadAllText(f.Rows.SaltPath);
        var answersBefore = (f.Store.Load().Answers(ConsentKinds.UsageHistory).Count, f.Store.Load().Answers(ConsentKinds.AgentNames).Count);
        f.Rows.FilesUnderFolder().ShouldBe(["2026-12.jsonl", "index.json", "names\\2026-12.jsonl", "salt.json", "write-pending.json", "write-pending.json.tmp"], ignoreOrder: true);

        var result = await f.NewClear(new FixedClock(Reading)).ClearAsync(Ct);

        result.ShouldBe(ClearResult.Done);
        f.Rows.FilesUnderFolder().ShouldBe(["cleared.json", "salt.json"]);
        f.Fs.Directory.Exists(f.Rows.NamesFolder).ShouldBeFalse();
        f.Fs.File.ReadAllText(f.Rows.SaltPath).ShouldBe(saltBefore);
        ClearedJson(f).ShouldBe(Ceiled);
        ClearedAtOfConsents(f).ShouldBe(Ceiled);
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeFalse();
        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.Given);
        f.Service.StateOf(ConsentKinds.AgentNames).ShouldBe(ConsentState.Given);
        (f.Store.Load().Answers(ConsentKinds.UsageHistory).Count, f.Store.Load().Answers(ConsentKinds.AgentNames).Count).ShouldBe(answersBefore);
    }

    [Fact]
    public async Task Clear_WatermarksDurableBeforeFirstDelete()
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        await StoreRowAsync(f, withNames: true);
        var seen = new List<string>();
        void Look(string path)
        {
            if (UnderFolder(f, path) && seen.Count == 0)
            {
                var clearedJson = f.Fs.File.Exists(ClearedJsonPath(f)) ? ClearedJson(f) : (DateTimeOffset?)null;
                seen.Add($"marker={f.Fs.File.Exists(f.Rows.MarkerPath)};consents={ClearedAtOfConsents(f)?.ToString("o")};cleared={clearedJson?.ToString("o")}");
            }
        }

        f.Rows.Hooked!.BeforeDelete = Look;
        f.Rows.HookedDir!.BeforeDirectoryDelete = Look;

        (await f.NewClear(new FixedClock(Reading)).ClearAsync(Ct)).ShouldBe(ClearResult.Done);

        seen.Count.ShouldBe(1, "the Clear deleted something under snapshots/");
        seen[0].ShouldBe($"marker=True;consents={Ceiled:o};cleared={Ceiled:o}");
    }

    [Fact]
    public async Task Clear_JournalPresent_DeletedNotRolledForward()
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        await StoreRowAsync(f);
        var second = await f.SliceAsync("s2");
        f.Rows.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination.EndsWith(".jsonl", StringComparison.Ordinal))
            {
                throw new IOException("The process was killed before a month file was written.");
            }
        };
        await Should.ThrowAsync<IOException>(() => f.UpsertAsync(second));
        f.Fs.File.Exists(f.Rows.JournalPath).ShouldBeTrue("the killed write left its journal");

        var rolledForward = false;
        f.Rows.Hooked.BeforeMove = (_, destination) => rolledForward |= destination.EndsWith(".jsonl", StringComparison.Ordinal);
        (await f.NewClear(new FixedClock(Reading)).ClearAsync(Ct)).ShouldBe(ClearResult.Done);

        rolledForward.ShouldBeFalse("a journal is deleted by the Clear, never rolled forward");
        f.Fs.File.Exists(f.Rows.JournalPath).ShouldBeFalse();
        f.Rows.Stored("2026-12").ShouldBeEmpty();
        (await f.Snapshots.ReadAsync(Ct)).Rows.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("new-text-pending")]
    [InlineData("new-text-declined")]
    [InlineData("declined")]
    [InlineData("salt-missing")]
    [InlineData("journal-unreadable")]
    [InlineData("month-file-without-index")]
    public async Task Clear_InPausedState_Works(string state)
    {
        var f = new ConsentFixture();
        if (state == "declined")
        {
            f.Seed(Kind(ConsentKinds.UsageHistory, Answer("decline", 1, 1)));
            f.WriteFolder("2026-12.jsonl", "row");
            f.WriteFolder("index.json", "{\"schemaVersion\":1,\"entries\":{},\"sessions\":{}}");
        }
        else
        {
            await f.GiveHistoryAsync();
            await StoreRowAsync(f);
            switch (state)
            {
                case "new-text-pending":
                    f.Versions[ConsentKinds.UsageHistory] = 2;
                    f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.NewTextPending);
                    break;
                case "new-text-declined":
                    f.Versions[ConsentKinds.UsageHistory] = 2;
                    await f.Service.DeclineAsync(ConsentKinds.UsageHistory, Ct);
                    f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.NewTextDeclined);
                    break;
                case "salt-missing":
                    f.Fs.File.Delete(f.Rows.SaltPath);
                    break;
                case "journal-unreadable":
                    f.WriteFolder("write-pending.json", "not json");
                    break;
                default:
                    f.Fs.File.Delete(f.Rows.IndexPath);
                    break;
            }
        }

        f.Fs.File.Exists(f.Rows.MonthPath("2026-12")).ShouldBeTrue();

        (await f.NewClear(new FixedClock(Reading)).ClearAsync(Ct)).ShouldBe(ClearResult.Done);

        f.Rows.FilesUnderFolder().ShouldBe(state == "salt-missing" || state == "declined" ? ["cleared.json"] : ["cleared.json", "salt.json"]);
        ClearedJson(f).ShouldBe(Ceiled);
        ClearedAtOfConsents(f).ShouldBe(Ceiled);
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeFalse();
    }

    [Fact]
    public async Task Clear_FailureBeforeMarker_NothingClearedReportsFailure()
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        await StoreRowAsync(f, withNames: true);
        var filesBefore = f.AllFiles();
        var consentsBefore = f.ReadConsents();
        f.Rows.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination == f.Rows.MarkerPath)
            {
                throw new IOException("The marker could not be written.");
            }
        };

        var result = await f.NewClear(new FixedClock(Reading)).ClearAsync(Ct);

        result.ShouldBe(ClearResult.Failed);
        f.ReadConsents().ShouldBe(consentsBefore);
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeFalse();
        f.Fs.File.Exists(ClearedJsonPath(f)).ShouldBeFalse();
        f.AllFiles().Except(["snapshots.clear-pending.tmp"]).ShouldBe(filesBefore);
        f.Rows.Stored("2026-12").Count.ShouldBe(1);
        f.Rows.StoredNames("2026-12").Count.ShouldBe(1);

        // The control: the same Clear without the failure deletes.
        f.Rows.Hooked.BeforeMove = null;
        (await f.NewClear(new FixedClock(Reading)).ClearAsync(Ct)).ShouldBe(ClearResult.Done);
        f.Rows.Stored("2026-12").ShouldBeEmpty();
    }

    [Fact]
    public async Task Clear_InstantTakenInsideStoreLock()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        await StoreRowAsync(f);
        var clock = new LockProbeClock(() => f.Snapshots.ReadClearedAtAsync(Ct), Reading);

        (await f.NewClear(clock).ClearAsync(Ct)).ShouldBe(ClearResult.Done);

        clock.Reads.ShouldBe(1);
        clock.StoreWasBlocked.ShouldBeTrue("the clock is read while the store lock is held");
        await clock.Probe!;
    }

    private sealed class LockProbeClock(Func<Task> probe, DateTimeOffset at) : TimeProvider
    {
        public int Reads { get; private set; }

        public bool StoreWasBlocked { get; private set; }

        public Task? Probe { get; private set; }

        public override DateTimeOffset GetUtcNow()
        {
            Reads++;
            Probe = Task.Run(probe);
            StoreWasBlocked = !Probe.Wait(TimeSpan.FromMilliseconds(200));
            return at;
        }
    }

    [Fact]
    public async Task Clear_LaterStoredWatermarkKept_BothCopies()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        await StoreRowAsync(f);
        var later = Ceiled.AddDays(3);
        var record = f.Store.Load();
        record.SetClearedAt(later);
        f.Store.Write(record).ShouldBeTrue();
        f.WriteFolder("cleared.json", "{\"clearedAt\":\"" + later.ToString("o", CultureInfo.InvariantCulture) + "\",\"schemaVersion\":1}");

        (await f.NewClear(new FixedClock(Reading)).ClearAsync(Ct)).ShouldBe(ClearResult.Done);

        f.Rows.Stored("2026-12").ShouldBeEmpty();
        ClearedAtOfConsents(f).ShouldBe(later);
        ClearedJson(f).ShouldBe(later);

        // Two Clears: the second, at an earlier instant (the stored time is later than both), moves neither copy back.
        (await f.NewClear(new FixedClock(Reading.AddDays(1))).ClearAsync(Ct)).ShouldBe(ClearResult.Done);
        ClearedAtOfConsents(f).ShouldBe(later);
        ClearedJson(f).ShouldBe(later);
    }

    [Theory]
    [InlineData("never-asked")]
    [InlineData("declined-only")]
    [InlineData("withdrawn-and-finished")]
    public async Task Clear_NoSnapshotsFolder_NothingToClearCreatesNothing(string state)
    {
        var f = new ConsentFixture();
        if (state == "declined-only")
        {
            await f.Service.DeclineAsync(ConsentKinds.UsageHistory, Ct);
        }
        else if (state == "withdrawn-and-finished")
        {
            await f.GiveHistoryAsync();
            await f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct);
        }

        f.Fs.Directory.Exists(f.Folder).ShouldBeFalse();
        var filesBefore = f.AllFiles();
        var consentsBefore = f.Fs.File.Exists(f.ConsentsPath) ? f.ReadConsents() : null;

        (await f.NewClear(new FixedClock(Reading)).ClearAsync(Ct)).ShouldBe(ClearResult.NothingToClear);

        f.AllFiles().ShouldBe(filesBefore);
        f.Fs.Directory.Exists(f.Folder).ShouldBeFalse();
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeFalse();
        f.Fs.File.Exists(f.Rows.LockPath).ShouldBe(filesBefore.Contains("snapshots.lock"));
        (f.Fs.File.Exists(f.ConsentsPath) ? f.ReadConsents() : null).ShouldBe(consentsBefore);

        // The control: once the history is given, the same flow does write.
        await f.GiveHistoryAsync();
        await StoreRowAsync(f);
        (await f.NewClear(new FixedClock(Reading)).ClearAsync(Ct)).ShouldBe(ClearResult.Done);
        f.Fs.File.Exists(ClearedJsonPath(f)).ShouldBeTrue();
    }

    [Fact]
    public async Task Clear_DuringWriterUpsert_Serialised()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        var slice = await f.SliceAsync();
        Task<ClearResult>? clear = null;
        var clearFinishedWhileUpsertHeldLock = true;
        f.Rows.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination.EndsWith(".jsonl", StringComparison.Ordinal) && clear is null)
            {
                clear = Task.Run(() => f.NewClear(new FixedClock(Reading)).ClearAsync(Ct));
                clearFinishedWhileUpsertHeldLock = clear.Wait(TimeSpan.FromMilliseconds(200));
            }
        };

        var upsert = await f.UpsertAsync(slice);

        upsert.ShouldBe(SnapshotStoreResult.Written);
        (clear is not null).ShouldBeTrue();
        clearFinishedWhileUpsertHeldLock.ShouldBeFalse("the Clear waits for the upsert that holds the lock");
        (await clear).ShouldBe(ClearResult.Done);
        f.Rows.Stored("2026-12").ShouldBeEmpty("the rows the upsert wrote were deleted by the Clear that ran after it");
        ClearedJson(f).ShouldBe(Ceiled);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("unreadable")]
    public async Task Clear_ConsentRecordMissingOrUnreadable_ClearedJsonOnly_RecordUntouched(string record)
    {
        var f = new ConsentFixture();
        f.WriteFolder("2026-12.jsonl", "row");
        f.WriteFolder("index.json", "{\"schemaVersion\":1,\"entries\":{},\"sessions\":{}}");
        if (record == "unreadable")
        {
            f.WriteRoot("consents.json", "not json");
        }

        (await f.NewClear(new FixedClock(Reading)).ClearAsync(Ct)).ShouldBe(ClearResult.Done);

        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "2026-12.jsonl")).ShouldBeFalse();
        ClearedJson(f).ShouldBe(Ceiled);
        f.Fs.File.Exists(f.ConsentsPath).ShouldBe(record == "unreadable");
        if (record == "unreadable")
        {
            f.ReadConsents().ShouldBe("not json");
        }

        f.AsideFiles().ShouldBeEmpty();
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeFalse();
    }

    [Fact]
    public async Task Clear_AfterUnfinishedWithdrawal_FinishesWithdrawalWritesNoWatermark()
    {
        var h = new PassHarness();
        var f = h.Fx;
        await f.GiveBothAsync();
        h.AddClaude("s1");
        h.AddClaude("s2");
        await h.RunAsync();
        var firstSaltId = (await f.Snapshots.GetProjectHasherAsync(Ct))!.SaltId;
        h.StoredRows().Select(r => r.SessionId).Order().ShouldBe(["s1", "s2"]);
        h.StoredRows().ShouldAllBe(r => r.SaltId == firstSaltId);
        var firstSalt = f.Fs.File.ReadAllText(f.Rows.SaltPath);
        f.WriteRoot("consents.unreadable-20261201T100000Z.json", "x");
        var failed = false;
        f.Rows.HookedDir!.BeforeDirectoryDelete = _ =>
        {
            if (!failed)
            {
                failed = true;
                throw new IOException("The folder is held by another process.");
            }
        };
        await Should.ThrowAsync<IOException>(() => f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct));
        f.Rows.HookedDir.BeforeDirectoryDelete = null;
        f.Fs.Directory.Exists(f.Folder).ShouldBeTrue("the withdrawal's delete failed once");
        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.Withdrawn);

        (await f.NewClear(new FixedClock(Reading)).ClearAsync(Ct)).ShouldBe(ClearResult.Done);

        f.Fs.Directory.Exists(f.Folder).ShouldBeFalse();
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeFalse();
        f.Fs.File.Exists(f.Rows.LockPath).ShouldBeFalse();
        f.AsideFiles().ShouldBeEmpty();
        f.AllFiles().ShouldBe(["consents.json"]);
        ClearedAtOfConsents(f).ShouldBeNull();

        // A later give is a grant after a withdrawal: a new salt, no watermark. No pass runs between the withdrawal and the give, so the
        // pass still remembers both sessions with unchanged signatures: only the new salt id of its epoch can make it parse them again.
        await f.GiveHistoryAsync();
        f.Fs.File.ReadAllText(f.Rows.SaltPath).ShouldNotBe(firstSalt);
        f.Fs.File.Exists(ClearedJsonPath(f)).ShouldBeFalse();
        ClearedAtOfConsents(f).ShouldBeNull();
        var newSaltId = (await f.Snapshots.GetProjectHasherAsync(Ct))!.SaltId;
        newSaltId.ShouldNotBe(firstSaltId);
        var parsedBefore = h.Claude.ParseCalls.Count;

        await h.RunAsync();

        var parsedAgain = h.Claude.ParseCalls.Skip(parsedBefore).ToList();
        parsedAgain.Select(c => c.Group.SessionId).Order().ShouldBe(["s1", "s2"]);
        parsedAgain.ShouldAllBe(c => c.Options.NotBefore == null);
        h.StoredRows().Select(r => r.SessionId).Order().ShouldBe(["s1", "s2"]);
        h.StoredRows().ShouldAllBe(r => r.SaltId == newSaltId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Clear_NoSnapshotsFolderWhileGiven_WatermarkInConsentRecordOnly(bool sameStore)
    {
        var s = new WriterScenario();
        var f = s.Fx;
        await s.GiveHistoryAsync();

        // One unit an hour before the Clear and one an hour after it, in a transcript that has settled.
        s.Clock.Set(Ceiled.AddHours(3));
        s.Main(TimeSpan.FromMinutes(30), Usr(D(22, 9, 0, 12)), Asst(D(22, 9, 0, 12), "m1"), Usr(D(22, 11, 0, 12)), Asst(D(22, 11, 0, 12), "m2"));
        f.Fs.Directory.Delete(f.Folder, recursive: true);
        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.Given);

        (await f.NewClear(new FixedClock(Reading)).ClearAsync(Ct)).ShouldBe(ClearResult.Done);

        ClearedAtOfConsents(f).ShouldBe(Ceiled);
        f.Fs.Directory.Exists(f.Folder).ShouldBeFalse();
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeFalse();
        f.AllFiles().ShouldNotContain(file => file.EndsWith("cleared.json", StringComparison.Ordinal), "a Clear with no folder creates no cleared.json");

        // The user's action "start a new project key" (ADR-0008, #562): the same store that wrote before, or a store with no memory of the folder, as after a restart.
        var action = sameStore ? f.NewProjectKey() : f.NewProjectKeyOn(f.NewStoreProcess());
        (await action.StartNewProjectKeyAsync(Ct)).ShouldBe(NewProjectKeyResult.Created);
        f.Fs.File.Exists(ClearedJsonPath(f)).ShouldBeTrue("the action re-seeds the missing cleared.json");
        ClearedJson(f).ShouldBe(Ceiled, "the action re-seeds the missing cleared.json from the record");
        ClearedAtOfConsents(f).ShouldBe(Ceiled, "the action leaves the record's copy as it is");

        await s.PassOnlyAsync();

        s.StoredTurns().ShouldBe(1, "the unit after the Clear is written, the one before it never comes back");
        s.Stored().ShouldContain(r => r.Model == null, "the user turn after the Clear has its row");
    }

    [Fact]
    public async Task Clear_ConsentRecordAccessRuleFails_DeletesWithWatermarkInClearedJson()
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        await StoreRowAsync(f, withNames: true);
        var consentsBefore = f.ReadConsents();
        f.Files.Succeeds = false;
        var seen = new List<string>();
        void Look(string path)
        {
            if (UnderFolder(f, path) && seen.Count == 0)
            {
                seen.Add(f.Fs.File.Exists(ClearedJsonPath(f)) ? ClearedJson(f).ToString("o") : "none");
            }
        }

        f.Rows.Hooked!.BeforeDelete = Look;
        f.Rows.HookedDir!.BeforeDirectoryDelete = Look;
        f.Rows.FilesUnderFolder().ShouldContain("2026-12.jsonl");

        var result = await f.NewClear(new FixedClock(Reading)).ClearAsync(Ct);

        result.ShouldBe(ClearResult.DoneWithoutAccessRule);
        seen.ShouldBe([Ceiled.ToString("o")], "cleared.json holds the Clear time before the first delete");
        f.ReadConsents().ShouldBe(consentsBefore);
        f.AllFiles().ShouldNotContain(file => file.EndsWith(".tmp", StringComparison.Ordinal));
        ClearedJson(f).ShouldBe(Ceiled);
        f.Rows.FilesUnderFolder().ShouldBe(["cleared.json", "salt.json"]);
        f.Fs.Directory.Exists(f.Rows.NamesFolder).ShouldBeFalse();
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeFalse();
    }

    [Theory]
    [InlineData("access-rule-fails")]
    [InlineData("record-missing-marker-present")]
    public async Task Clear_NoFolderAndRecordNotWritable_FailedMarkerKept(string state)
    {
        var f = new ConsentFixture();
        if (state == "access-rule-fails")
        {
            await f.GiveHistoryAsync();
            f.Fs.Directory.Delete(f.Folder, recursive: true);
            f.Files.Succeeds = false;
        }
        else
        {
            await f.Snapshots.RunExclusiveAsync(steps => steps.WriteClearMarker(Ceiled.AddDays(-1)), Ct);
        }

        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBe(state == "record-missing-marker-present");
        var consentsBefore = f.Fs.File.Exists(f.ConsentsPath) ? f.ReadConsents() : null;

        (await f.NewClear(new FixedClock(Reading)).ClearAsync(Ct)).ShouldBe(ClearResult.Failed);

        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeTrue("no copy of the watermark is durable, so the Clear is not finished");
        f.Fs.Directory.Exists(f.Folder).ShouldBeFalse();
        f.AllFiles().ShouldNotContain(file => file.EndsWith("cleared.json", StringComparison.Ordinal));
        (f.Fs.File.Exists(f.ConsentsPath) ? f.ReadConsents() : null).ShouldBe(consentsBefore);

        if (state == "access-rule-fails")
        {
            // The control: a retry once the record can be written finishes the Clear.
            f.Files.Succeeds = true;
            (await f.NewClear(new FixedClock(Reading.AddHours(1))).ClearAsync(Ct)).ShouldBe(ClearResult.Done);
            ClearedAtOfConsents(f).ShouldBe(Ceiled.AddHours(1));
            f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeFalse();
        }
    }

    [Theory]
    [InlineData("aside-file")]
    [InlineData("marker")]
    [InlineData("folder")]
    public async Task Clear_AfterFinishedWithdrawal_LeftoverOnly_FinishesWithdrawal(string leftover)
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        await f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct);
        switch (leftover)
        {
            case "aside-file":
                f.WriteRoot("consents.unreadable-20261201T100000Z.json", "x");
                break;
            case "marker":
                await f.Snapshots.RunExclusiveAsync(steps => steps.WriteClearMarker(Ceiled.AddDays(-1)), Ct);
                break;
            default:
                f.WriteFolder("2026-12.jsonl", "row");
                break;
        }

        f.AsideFiles().Count.ShouldBe(leftover == "aside-file" ? 1 : 0);
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBe(leftover == "marker");
        f.Fs.Directory.Exists(f.Folder).ShouldBe(leftover == "folder");

        (await f.NewClear(new FixedClock(Reading)).ClearAsync(Ct)).ShouldBe(ClearResult.Done);

        f.AllFiles().ShouldBe(["consents.json"]);
        ClearedAtOfConsents(f).ShouldBeNull();
        f.Fs.File.Exists(f.Rows.LockPath).ShouldBeFalse();
    }
}
