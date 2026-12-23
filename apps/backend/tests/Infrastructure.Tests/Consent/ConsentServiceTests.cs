using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Consent.ConsentFixture;

namespace SessionInsights.Infrastructure.Tests.Consent;

public sealed class ConsentServiceTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private static JsonArray Answers(ConsentFixture f, string kind) =>
        JsonNode.Parse(f.ReadConsents())!["kinds"]![kind]!["answers"]!.AsArray();

    private static string Actions(ConsentFixture f, string kind) =>
        string.Join(',', Answers(f, kind).Select(a => (string)a!["action"]!));

    [Fact]
    public async Task ConsentStore_WithdrawThenRegrant_KeepsAllAnswers()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        await f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct);
        await f.GiveHistoryAsync();
        Actions(f, ConsentKinds.UsageHistory).ShouldBe("give,withdraw,give");
        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.Given);
    }

    [Fact]
    public async Task ConsentStore_WithdrawHistory_WithdrawsNamesAndRemovesClearedAt()
    {
        var f = new ConsentFixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)).Replace("]}", "],\"clearedAt\":\"2026-12-02T00:00:00Z\"}") + "," + Kind(ConsentKinds.AgentNames, Answer("give", 1, 2)));
        await f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct);
        Actions(f, ConsentKinds.AgentNames).ShouldBe("give,withdraw");
        Actions(f, ConsentKinds.UsageHistory).ShouldBe("give,withdraw");
        JsonNode.Parse(f.ReadConsents())!["kinds"]![ConsentKinds.UsageHistory]!["clearedAt"].ShouldBeNull();
        f.Fs.File.Exists(f.ConsentsPath).ShouldBeTrue();
    }

    [Fact]
    public async Task ConsentStore_WithdrawHistory_NamesNeverGiven_NoNamesAnswerAdded()
    {
        var f = new ConsentFixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)) + "," + Kind(ConsentKinds.AgentNames, Answer("decline", 1, 2)));
        await f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct);
        Actions(f, ConsentKinds.AgentNames).ShouldBe("decline");
    }

    [Fact]
    public async Task ConsentStore_RegrantHistory_NamesShowNotAsked()
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        await f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct);
        await f.GiveHistoryAsync();
        f.Service.StateOf(ConsentKinds.AgentNames).ShouldBe(ConsentState.NotAsked);
    }

    [Fact]
    public async Task ConsentStore_GrantNewHistoryTextVersion_NamesStayGiven()
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        f.Versions[ConsentKinds.UsageHistory] = 2;
        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.NewTextPending);
        await f.GiveHistoryAsync();
        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.Given);
        f.Service.StateOf(ConsentKinds.AgentNames).ShouldBe(ConsentState.Given);
    }

    [Fact]
    public async Task ConsentStore_NewTextVersion_PausesThatKindOnly()
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        f.Versions[ConsentKinds.AgentNames] = 2;
        f.Gate.IsGiven(ConsentKinds.UsageHistory).ShouldBeTrue();
        f.Gate.IsGiven(ConsentKinds.AgentNames).ShouldBeFalse();
    }

    [Fact]
    public async Task ConsentStore_DeclineNewText_DeletesNothing()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        f.WriteFolder("2026-12.jsonl", "row");
        f.Versions[ConsentKinds.UsageHistory] = 2;
        await f.Service.DeclineAsync(ConsentKinds.UsageHistory, Ct);
        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.NewTextDeclined);
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "2026-12.jsonl")).ShouldBeTrue();
        f.Service.PromptAsks(ConsentKinds.UsageHistory).ShouldBeFalse();
    }

    [Fact]
    public async Task ConsentStore_NamesWithoutHistory_Refused()
    {
        var f = new ConsentFixture();
        (await f.Service.GiveAsync(ConsentKinds.AgentNames, Ct)).ShouldBe(ConsentChangeResult.NamesNeedHistory);
        f.Fs.File.Exists(f.ConsentsPath).ShouldBeFalse();
    }

    [Fact]
    public async Task ConsentStore_NamesWithdrawWhileHistoryNotGiven_Allowed()
    {
        var f = new ConsentFixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1), Answer("decline", 2, 2)) + "," + Kind(ConsentKinds.AgentNames, Answer("give", 1, 3)));
        f.Versions[ConsentKinds.UsageHistory] = 2;
        (await f.Service.WithdrawAsync(ConsentKinds.AgentNames, Ct)).ShouldBe(ConsentChangeResult.Done);
        Actions(f, ConsentKinds.AgentNames).ShouldBe("give,withdraw");
    }

    [Fact]
    public async Task ConsentStore_OtherKindEntries_PreservedNeverCreated()
    {
        var f = new ConsentFixture();
        var other = "\"prompt-records\":{\"answers\":[{\"action\":\"give\",\"textVersion\":7,\"at\":\"2026-11-01T00:00:00Z\",\"extra\":1}]}";
        f.Seed(other);
        await f.GiveBothAsync();
        await f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct);
        var kinds = JsonNode.Parse(f.ReadConsents())!["kinds"]!.AsObject();
        kinds["prompt-records"]!.ToJsonString().ShouldBe(JsonNode.Parse("{" + other + "}")!["prompt-records"]!.ToJsonString());
        kinds.ContainsKey("effort-ratings").ShouldBeFalse();
        kinds.ContainsKey("build-test-outcomes").ShouldBeFalse();
    }

    [Fact]
    public async Task ConsentStore_SettingsJsonWrittenByTerminalStore_ConsentUnaffected()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        f.WriteRoot("settings.json", "{\"terminal\":\"x\"}");
        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.Given);
        Actions(f, ConsentKinds.UsageHistory).ShouldBe("give");
    }

    [Fact]
    public async Task ConsentStore_UnreadableRenamedAside_NothingDeleted()
    {
        var f = new ConsentFixture();
        f.WriteRoot("consents.json", "{ not json");
        f.WriteFolder("2026-12.jsonl", "row");
        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.RecordUnreadable);
        await f.Service.StartAsync(Ct);
        f.AsideFiles().Count.ShouldBe(1);
        f.AsideFiles()[0].ShouldMatch(@"consents\.unreadable-\d{8}T\d{6}Z\.json$");
        f.Fs.File.Exists(f.ConsentsPath).ShouldBeFalse();
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "2026-12.jsonl")).ShouldBeTrue();
        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.RecordMissing);
    }

    [Fact]
    public async Task Withdraw_History_DeletesAsideConsentFiles()
    {
        var f = new ConsentFixture();
        f.WriteRoot("consents.unreadable-20261201T100000Z.json", "x");
        await f.GiveHistoryAsync();
        await f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct);
        f.AsideFiles().ShouldBeEmpty();
        f.Fs.Directory.Exists(f.Folder).ShouldBeFalse();
        f.Fs.File.Exists(f.LockPathOf()).ShouldBeFalse();
    }

    [Fact]
    public async Task AsideConsentFile_KeptAfterDeclineClearAndNamesWithdrawal()
    {
        var f = new ConsentFixture();
        f.WriteRoot("consents.unreadable-20261201T100000Z.json", "x");
        await f.Service.DeclineAsync(ConsentKinds.UsageHistory, Ct);
        await f.GiveHistoryAsync();
        await f.GiveHistoryAsync();
        await f.Service.GiveAsync(ConsentKinds.AgentNames, Ct);
        await f.Service.WithdrawAsync(ConsentKinds.AgentNames, Ct);
        f.AsideFiles().Count.ShouldBe(1);
    }

    [Fact]
    public async Task Withdraw_AnswerDurableBeforeAnyDelete()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        f.WriteFolder("2026-12.jsonl", "row");
        string? seen = null;
        f.Rows.Hooked!.BeforeDelete = _ => seen ??= f.ReadConsents();
        await f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct);
        seen.ShouldNotBeNull();
        seen.ShouldContain("withdraw");
    }

    [Fact]
    public async Task Grant_First_NoAnswersNoFiles_SaltCreated()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "salt.json")).ShouldBeTrue();
    }

    [Fact]
    public async Task Grant_AfterDeclineOnly_NoFiles_SaltCreated()
    {
        var f = new ConsentFixture();
        await f.Service.DeclineAsync(ConsentKinds.UsageHistory, Ct);
        await f.GiveHistoryAsync();
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "salt.json")).ShouldBeTrue();
    }

    [Fact]
    public async Task Grant_AfterLostRecord_RowsPresent_KeepsWatermarkNoNewSalt()
    {
        var f = new ConsentFixture();
        f.WriteFolder("2026-12.jsonl", "row");
        f.WriteFolder("cleared.json", "{\"clearedAt\":\"2026-12-02T00:00:00Z\",\"schemaVersion\":1}");
        await f.GiveHistoryAsync();
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "salt.json")).ShouldBeFalse();
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "cleared.json")).ShouldBeTrue();
    }

    [Fact]
    public async Task Grant_AfterLostRecord_AsideFileOnly_NoNewSalt()
    {
        var f = new ConsentFixture();
        f.WriteRoot("consents.unreadable-20261201T100000Z.json", "x");
        await f.GiveHistoryAsync();
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "salt.json")).ShouldBeFalse();
    }

    [Fact]
    public async Task Grant_AfterWithdrawal_NoWatermarkAndNewSalt()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        var first = f.Fs.File.ReadAllText(f.Fs.Path.Combine(f.Folder, "salt.json"));
        await f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct);
        await f.GiveHistoryAsync();
        var second = f.Fs.File.ReadAllText(f.Fs.Path.Combine(f.Folder, "salt.json"));
        second.ShouldNotBe(first);
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "cleared.json")).ShouldBeFalse();
    }

    [Fact]
    public async Task Startup_FreshInstall_NoRecord_NotAskedPromptOpens()
    {
        var f = new ConsentFixture();
        await f.Service.StartAsync(Ct);
        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.NotAsked);
        f.Service.PromptAsks(ConsentKinds.UsageHistory).ShouldBeTrue();
        f.AllFiles().ShouldBeEmpty();
    }

    [Fact]
    public async Task Startup_ConsentsMissingSnapshotsPresent_NothingDeleted()
    {
        var f = new ConsentFixture();
        f.WriteFolder("2026-12.jsonl", "row");
        f.WriteFolder("write-pending.json", "{}");
        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.RecordMissing);
        await f.Service.StartAsync(Ct);
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "2026-12.jsonl")).ShouldBeTrue();
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "write-pending.json")).ShouldBeTrue();
        f.Service.PromptAsks(ConsentKinds.UsageHistory).ShouldBeTrue();
    }

    [Fact]
    public async Task Reask_AfterUnreadableOrMissing_DeclineKeepsData()
    {
        var f = new ConsentFixture();
        f.WriteFolder("2026-12.jsonl", "row");
        await f.Service.DeclineAsync(ConsentKinds.UsageHistory, Ct);
        f.Service.PromptAsks(ConsentKinds.UsageHistory).ShouldBeFalse();
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "2026-12.jsonl")).ShouldBeTrue();
    }

    [Fact]
    public async Task Startup_WithdrawalRecordedDataPresent_Finished()
    {
        var f = new ConsentFixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1), Answer("withdraw", 1, 2)));
        f.WriteFolder("2026-12.jsonl", "row");
        f.WriteFolder("write-pending.json", "{}");
        f.WriteRoot("snapshots.clear-pending", "x");
        f.WriteRoot("consents.unreadable-20261201T100000Z.json", "x");
        await f.Service.StartAsync(Ct);
        f.Fs.Directory.Exists(f.Folder).ShouldBeFalse();
        f.AllFiles().ShouldBe(["consents.json"]);
    }

    [Fact]
    public async Task Startup_Paused_DataKept()
    {
        var f = new ConsentFixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)));
        f.Versions[ConsentKinds.UsageHistory] = 2;
        f.WriteFolder("2026-12.jsonl", "row");
        f.WriteFolder("write-pending.json", "{}");
        await f.Service.StartAsync(Ct);
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "2026-12.jsonl")).ShouldBeTrue();
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "write-pending.json")).ShouldBeTrue();
    }

    [Fact]
    public async Task Startup_NotGiven_IndexEntriesWithoutRowKept()
    {
        var f = new ConsentFixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, Answer("decline", 1, 1)));
        var index = "{\"schemaVersion\":1,\"entries\":{\"orphan\":{\"month\":\"2026-12\"}},\"sessions\":{}}";
        f.WriteFolder("index.json", index);
        await f.Service.StartAsync(Ct);
        f.Fs.File.ReadAllText(f.Fs.Path.Combine(f.Folder, "index.json")).ShouldBe(index);
    }

    [Fact]
    public async Task Startup_Given_IndexEntriesWithoutRowRemoved()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        f.WriteFolder("index.json", "{\"schemaVersion\":1,\"entries\":{\"orphan\":{\"month\":\"2026-12\"}},\"sessions\":{}}");
        await f.Service.StartAsync(Ct);
        f.Fs.File.ReadAllText(f.Fs.Path.Combine(f.Folder, "index.json")).ShouldNotContain("orphan");
    }

    [Fact]
    public async Task Startup_SaltLost_JournalNotRolledForwardNothingDeleted()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        f.Fs.File.Delete(f.Fs.Path.Combine(f.Folder, "salt.json"));
        f.WriteFolder("2026-12.jsonl", "row");
        f.WriteFolder("write-pending.json", "{\"schemaVersion\":1,\"rows\":[],\"deleted\":[],\"sessions\":{}}");
        await f.Service.StartAsync(Ct);
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "write-pending.json")).ShouldBeTrue();
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "2026-12.jsonl")).ShouldBeTrue();
    }

    [Fact]
    public async Task Startup_IndexMissingWithMonthFiles_JournalNotRolledForward()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        f.WriteFolder("2026-12.jsonl", "row");
        f.WriteFolder("write-pending.json", "{\"schemaVersion\":1,\"rows\":[],\"deleted\":[],\"sessions\":{}}");
        await f.Service.StartAsync(Ct);
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "write-pending.json")).ShouldBeTrue();
    }

    [Fact]
    public async Task Startup_JournalWhileNotGiven_KeptNotRolledForward()
    {
        var f = new ConsentFixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1), Answer("decline", 2, 2)));
        f.Versions[ConsentKinds.UsageHistory] = 2;
        f.WriteFolder("write-pending.json", "{\"schemaVersion\":1,\"rows\":[],\"deleted\":[],\"sessions\":{}}");
        await f.Service.StartAsync(Ct);
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "write-pending.json")).ShouldBeTrue();
    }

    [Fact]
    public async Task Startup_Order_ConsentThenWithdrawalThenClearThenRollForwardThenIndexCleanup()
    {
        // Given: a journal that changes the index is rolled forward first (the first index write still holds the orphan entry),
        // then the orphan index entry is removed (the last index write does not).
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        f.WriteFolder("index.json", "{\"schemaVersion\":1,\"entries\":{\"orphan\":{\"month\":\"2026-12\"}},\"sessions\":{}}");
        f.WriteFolder("write-pending.json", "{\"schemaVersion\":1,\"rows\":[],\"deleted\":[],\"sessions\":{\"k\":[\"g\"]}}");
        var indexWrites = new System.Collections.Generic.List<string>();
        f.Rows.Hooked!.BeforeMove = (src, dest) =>
        {
            if (dest.EndsWith("index.json", StringComparison.Ordinal))
            {
                indexWrites.Add(f.Fs.File.ReadAllText(src));
            }
        };
        await f.Service.StartAsync(Ct);
        indexWrites.Count.ShouldBe(2);
        indexWrites[0].ShouldContain("orphan");
        indexWrites[0].ShouldContain("\"k\"");
        indexWrites[1].ShouldNotContain("orphan");
        indexWrites[1].ShouldContain("\"k\"");
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "write-pending.json")).ShouldBeFalse();
        f.Fs.File.ReadAllText(f.Fs.Path.Combine(f.Folder, "index.json")).ShouldNotContain("orphan");

        // A recorded withdrawal wins over a journal: the journal goes with the folder, never rolled forward.
        var g = new ConsentFixture();
        g.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1), Answer("withdraw", 1, 2)));
        g.WriteFolder("write-pending.json", "{\"schemaVersion\":1,\"rows\":[],\"deleted\":[],\"sessions\":{}}");
        g.WriteFolder("index.json", "{\"schemaVersion\":1,\"entries\":{},\"sessions\":{}}");
        await g.Service.StartAsync(Ct);
        g.Fs.Directory.Exists(g.Folder).ShouldBeFalse();
    }

    [Fact]
    public async Task Startup_WithdrawnWithJournal_JournalDeletedNeverRolledForward()
    {
        var f = new ConsentFixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1), Answer("withdraw", 1, 2)));
        f.WriteFolder("write-pending.json", "{}");
        await f.Service.StartAsync(Ct);
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "write-pending.json")).ShouldBeFalse();
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "2026-12.jsonl")).ShouldBeFalse();
    }

    [Fact]
    public async Task Withdraw_Names_RemovesJournalNameParts()
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        f.WriteFolder("write-pending.json", "{\"schemaVersion\":1,\"rows\":[],\"deleted\":[],\"sessions\":{},\"names\":[{\"month\":\"2026-12\",\"sliceId\":\"s\",\"names\":[]}]}");
        f.WriteFolder(Path.Combine("names", "2026-12.jsonl"), "n");
        await f.Service.WithdrawAsync(ConsentKinds.AgentNames, Ct);
        f.Fs.File.ReadAllText(f.Fs.Path.Combine(f.Folder, "write-pending.json")).ShouldNotContain("sliceId");
        f.Fs.Directory.Exists(f.Fs.Path.Combine(f.Folder, "names")).ShouldBeFalse();
    }

    [Fact]
    public async Task ConsentsJson_AclCannotBeSet_NothingWritten()
    {
        var f = new ConsentFixture();
        f.Files.Succeeds = false;
        (await f.Service.DeclineAsync(ConsentKinds.UsageHistory, Ct)).ShouldBe(ConsentChangeResult.FileNotRestricted);
        f.AllFiles().ShouldBeEmpty();
    }

    [Fact]
    public async Task ConsentsJson_AclCannotBeSet_RootWithTokenAndLogs_LeavesOnlyThose()
    {
        var f = new ConsentFixture();
        f.WriteRoot("token", "x");
        f.WriteRoot(Path.Combine("logs", "a.log"), "y");
        f.Files.Succeeds = false;
        await f.Service.DeclineAsync(ConsentKinds.UsageHistory, Ct);
        f.AllFiles().ShouldBe([Path.Combine("logs", "a.log"), "token"]);
    }

    [Fact]
    public async Task ConsentsJson_LockCleanupFails_ResultOfTheAnswerIsKept()
    {
        var f = new ConsentFixture();
        f.Files.Succeeds = false;
        f.Rows.Hooked!.BeforeDelete = path =>
        {
            if (path.EndsWith("snapshots.lock", StringComparison.Ordinal))
            {
                throw new IOException("locked");
            }
        };
        (await f.Service.DeclineAsync(ConsentKinds.UsageHistory, Ct)).ShouldBe(ConsentChangeResult.FileNotRestricted);
    }

    [Fact]
    public async Task ConsentsJson_SuccessfulAnswer_KeepsLockFileAndRecord()
    {
        var f = new ConsentFixture();
        f.WriteRoot("token", "x");
        (await f.Service.DeclineAsync(ConsentKinds.UsageHistory, Ct)).ShouldBe(ConsentChangeResult.Done);
        f.AllFiles().ShouldBe(["consents.json", "snapshots.lock", "token"]);
    }

    private static ConsentFixture NamesWithdrawnAt(string journal, bool journalNewerThanWithdraw)
    {
        var f = new ConsentFixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)) + "," + Kind(ConsentKinds.AgentNames, Answer("give", 1, 2), Answer("withdraw", 1, 3)));
        f.WriteFolder("salt.json", "s");
        f.WriteFolder("write-pending.json", journal);
        var withdrawn = new DateTime(2026, 12, 1, 10, 3, 0, DateTimeKind.Utc);
        f.Fs.File.SetLastWriteTimeUtc(f.Fs.Path.Combine(f.Folder, "write-pending.json"), journalNewerThanWithdraw ? withdrawn.AddMinutes(5) : withdrawn.AddMinutes(-5));
        return f;
    }

    [Fact]
    public async Task Grant_Names_UnreadableJournalOlderThanWithdraw_IsDeleted()
    {
        var f = NamesWithdrawnAt("{ unreadable", journalNewerThanWithdraw: false);
        (await f.Service.GiveAsync(ConsentKinds.AgentNames, Ct)).ShouldBe(ConsentChangeResult.Done);
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "write-pending.json")).ShouldBeFalse();
        Actions(f, ConsentKinds.AgentNames).ShouldBe("give,withdraw,give");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5000)]
    public async Task Grant_Names_UnreadableJournalAtTheWithdrawTime_IsDeleted(long extraTicks)
    {
        // The withdraw answer is stored to the millisecond (10:03:00.000); a journal written in that same millisecond, even with
        // sub-millisecond ticks, counts as older.
        var f = NamesWithdrawnAt("{ unreadable", journalNewerThanWithdraw: false);
        var withdrawn = new DateTime(2026, 12, 1, 10, 3, 0, DateTimeKind.Utc);
        f.Fs.File.SetLastWriteTimeUtc(f.Fs.Path.Combine(f.Folder, "write-pending.json"), withdrawn.AddTicks(extraTicks));
        (await f.Service.GiveAsync(ConsentKinds.AgentNames, Ct)).ShouldBe(ConsentChangeResult.Done);
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "write-pending.json")).ShouldBeFalse();
    }

    [Fact]
    public async Task Grant_Names_UnreadableJournalNewerThanWithdraw_IsKept()
    {
        var f = NamesWithdrawnAt("{ unreadable", journalNewerThanWithdraw: true);
        f.WriteFolder(Path.Combine("names", "2026-12.jsonl"), "old name");
        (await f.Service.GiveAsync(ConsentKinds.AgentNames, Ct)).ShouldBe(ConsentChangeResult.Done);
        f.Fs.File.ReadAllText(f.Fs.Path.Combine(f.Folder, "write-pending.json")).ShouldBe("{ unreadable");
        f.Fs.Directory.Exists(f.Fs.Path.Combine(f.Folder, "names")).ShouldBeFalse();
    }

    [Fact]
    public async Task Grant_Names_UnreadableJournalAndNoWithdrawAnswer_IsKept()
    {
        var f = new ConsentFixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)) + "," + Kind(ConsentKinds.AgentNames, Answer("decline", 1, 2)));
        f.WriteFolder("write-pending.json", "{ unreadable");
        f.Fs.File.SetLastWriteTimeUtc(f.Fs.Path.Combine(f.Folder, "write-pending.json"), new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        (await f.Service.GiveAsync(ConsentKinds.AgentNames, Ct)).ShouldBe(ConsentChangeResult.Done);
        f.Fs.File.ReadAllText(f.Fs.Path.Combine(f.Folder, "write-pending.json")).ShouldBe("{ unreadable");
    }

    [Fact]
    public async Task Grant_Names_StaleJournalDeleteFails_ThrowsAndRecordsNoGive()
    {
        var f = NamesWithdrawnAt("{ unreadable", journalNewerThanWithdraw: false);
        f.Rows.Hooked!.BeforeDelete = path =>
        {
            if (path.EndsWith("write-pending.json", StringComparison.Ordinal))
            {
                throw new IOException("delete failed");
            }
        };
        await Should.ThrowAsync<IOException>(() => f.Service.GiveAsync(ConsentKinds.AgentNames, Ct));
        Actions(f, ConsentKinds.AgentNames).ShouldBe("give,withdraw");
    }

    [Fact]
    public async Task ConsentsJson_AnswerRewritingExistingRecord_KeepsLockFile()
    {
        var f = new ConsentFixture();
        f.WriteRoot("token", "x");
        await f.GiveHistoryAsync();
        await f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct);
        f.AllFiles().ShouldBe(["consents.json", "token"]);
        (await f.Service.DeclineAsync(ConsentKinds.AgentNames, Ct)).ShouldBe(ConsentChangeResult.Done);
        f.AllFiles().ShouldBe(["consents.json", "snapshots.lock", "token"]);
    }

    [Fact]
    public async Task Withdraw_Names_UnreadableJournalAndTemp_DeletedWhole()
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        f.WriteFolder("write-pending.json", "{ unreadable");
        f.WriteFolder("write-pending.json.tmp", "names");
        await f.Service.WithdrawAsync(ConsentKinds.AgentNames, Ct);
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "write-pending.json")).ShouldBeFalse();
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "write-pending.json.tmp")).ShouldBeFalse();
    }

    [Fact]
    public async Task Grant_Names_DeclineAfterWithdraw_StillFinishesTheWithdrawal()
    {
        var f = new ConsentFixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)) + "," + Kind(ConsentKinds.AgentNames, Answer("give", 1, 2), Answer("withdraw", 1, 3), Answer("decline", 1, 4)));
        f.WriteFolder("salt.json", "s");
        f.WriteFolder(Path.Combine("names", "2026-12.jsonl"), "old name");
        (await f.Service.GiveAsync(ConsentKinds.AgentNames, Ct)).ShouldBe(ConsentChangeResult.Done);
        f.Fs.Directory.Exists(f.Fs.Path.Combine(f.Folder, "names")).ShouldBeFalse();
    }

    [Fact]
    public async Task Grant_Names_UnfinishedWithdrawal_ReadableJournalWithNames_IsFinished()
    {
        var f = new ConsentFixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)) + "," + Kind(ConsentKinds.AgentNames, Answer("give", 1, 2), Answer("withdraw", 1, 3)));
        f.WriteFolder("salt.json", "s");
        f.WriteFolder("write-pending.json", "{\"schemaVersion\":1,\"rows\":[],\"deleted\":[],\"sessions\":{},\"names\":[{\"month\":\"2026-12\",\"sliceId\":\"s\",\"names\":[]}]}");
        (await f.Service.GiveAsync(ConsentKinds.AgentNames, Ct)).ShouldBe(ConsentChangeResult.Done);
        f.Fs.File.ReadAllText(f.Fs.Path.Combine(f.Folder, "write-pending.json")).ShouldNotContain("sliceId");
    }

    [Fact]
    public async Task ConsentsJson_AclCannotBeSet_FreshInstallLeavesNoDataRoot()
    {
        var f = new ConsentFixture();
        f.Files.Succeeds = false;
        await f.Service.DeclineAsync(ConsentKinds.UsageHistory, Ct);
        f.Fs.Directory.Exists(f.Root).ShouldBeFalse();
    }

    [Fact]
    public async Task Grant_Names_AfterFinishedWithdrawal_UnreadableJournalIsNotDeleted()
    {
        var f = new ConsentFixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)) + "," + Kind(ConsentKinds.AgentNames, Answer("give", 1, 2), Answer("withdraw", 1, 3)));
        f.WriteFolder("salt.json", "s");
        f.WriteFolder("write-pending.json", "{ unreadable");
        (await f.Service.GiveAsync(ConsentKinds.AgentNames, Ct)).ShouldBe(ConsentChangeResult.Done);
        f.Fs.File.ReadAllText(f.Fs.Path.Combine(f.Folder, "write-pending.json")).ShouldBe("{ unreadable");
    }

    [Fact]
    public async Task Grant_AfterRecordedWithdrawalWithDataLeft_OldDataGoneFirst()
    {
        var f = new ConsentFixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1), Answer("withdraw", 1, 2)));
        f.WriteFolder("2026-12.jsonl", "old row");
        f.WriteFolder("cleared.json", "{}");
        f.WriteFolder("salt.json", "old salt");
        f.WriteRoot("consents.unreadable-20261201T100000Z.json", "x");
        await f.GiveHistoryAsync();
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "2026-12.jsonl")).ShouldBeFalse();
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "cleared.json")).ShouldBeFalse();
        f.Fs.File.ReadAllText(f.Fs.Path.Combine(f.Folder, "salt.json")).ShouldNotBe("old salt");
        f.AsideFiles().ShouldBeEmpty();
        Actions(f, ConsentKinds.UsageHistory).ShouldBe("give,withdraw,give");
    }

    [Fact]
    public async Task Grant_AfterWithdrawalWhoseDeleteFails_RefusedAndNoGiveRecorded()
    {
        var f = new ConsentFixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1), Answer("withdraw", 1, 2)));
        f.WriteFolder("2026-12.jsonl", "old row");
        f.WriteRoot("consents.unreadable-20261201T100000Z.json", "x");
        f.Rows.Hooked!.BeforeDelete = path => throw new IOException("delete failed: " + path);
        await Should.ThrowAsync<IOException>(() => f.Service.GiveAsync(ConsentKinds.UsageHistory, Ct));
        Actions(f, ConsentKinds.UsageHistory).ShouldBe("give,withdraw");
    }

    [Fact]
    public async Task Grant_Names_AfterRecordedWithdrawalWithNamesLeft_NamesGoneFirst()
    {
        var f = new ConsentFixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)) + "," + Kind(ConsentKinds.AgentNames, Answer("give", 1, 2), Answer("withdraw", 1, 3)));
        f.WriteFolder("salt.json", "s");
        f.WriteFolder(Path.Combine("names", "2026-12.jsonl"), "old name");
        (await f.Service.GiveAsync(ConsentKinds.AgentNames, Ct)).ShouldBe(ConsentChangeResult.Done);
        f.Fs.Directory.Exists(f.Fs.Path.Combine(f.Folder, "names")).ShouldBeFalse();
        Actions(f, ConsentKinds.AgentNames).ShouldBe("give,withdraw,give");
    }

    private const string JournalWithNames = "{\"schemaVersion\":1,\"rows\":[],\"deleted\":[],\"sessions\":{},\"names\":[{\"month\":\"2026-12\",\"sliceId\":\"s\",\"names\":[]}]}";

    private static ConsentFixture NamesWithdrawnWithNamesLeft()
    {
        var f = new ConsentFixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)) + "," + Kind(ConsentKinds.AgentNames, Answer("give", 1, 2), Answer("withdraw", 1, 3)));
        f.WriteFolder("salt.json", "s");
        f.WriteFolder(Path.Combine("names", "2026-12.jsonl"), "old name");
        return f;
    }

    private static bool NamesFolderExists(ConsentFixture f) => f.Fs.Directory.Exists(f.Fs.Path.Combine(f.Folder, "names"));

    [Fact]
    public async Task Startup_NamesWithdrawnWithNamesLeft_NamesDeleted()
    {
        var f = NamesWithdrawnWithNamesLeft();
        await f.Service.StartAsync(Ct);
        NamesFolderExists(f).ShouldBeFalse();
        Actions(f, ConsentKinds.AgentNames).ShouldBe("give,withdraw");
        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.Given);
    }

    [Fact]
    public async Task Startup_NamesWithdrawn_UnreadableJournalOlderThanWithdraw_IsDeleted()
    {
        var f = NamesWithdrawnAt("{ unreadable", journalNewerThanWithdraw: false);
        await f.Service.StartAsync(Ct);
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "write-pending.json")).ShouldBeFalse();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5000)]
    public async Task Startup_NamesWithdrawn_UnreadableJournalAtTheWithdrawTime_IsDeleted(long extraTicks)
    {
        var f = NamesWithdrawnAt("{ unreadable", journalNewerThanWithdraw: false);
        var withdrawn = new DateTime(2026, 12, 1, 10, 3, 0, DateTimeKind.Utc);
        f.Fs.File.SetLastWriteTimeUtc(f.Fs.Path.Combine(f.Folder, "write-pending.json"), withdrawn.AddTicks(extraTicks));
        await f.Service.StartAsync(Ct);
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "write-pending.json")).ShouldBeFalse();
    }

    [Fact]
    public async Task Startup_NamesWithdrawn_UnreadableJournalNewerThanWithdraw_IsKeptAndNamesGo()
    {
        var f = NamesWithdrawnAt("{ unreadable", journalNewerThanWithdraw: true);
        f.WriteFolder(Path.Combine("names", "2026-12.jsonl"), "old name");
        await f.Service.StartAsync(Ct);
        f.Fs.File.ReadAllText(f.Fs.Path.Combine(f.Folder, "write-pending.json")).ShouldBe("{ unreadable");
        NamesFolderExists(f).ShouldBeFalse();
    }

    [Fact]
    public async Task Startup_NamesWithdrawnHistoryNotGiven_ReadableJournalNamePartsStripped()
    {
        var f = new ConsentFixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, Answer("decline", 1, 1)) + "," + Kind(ConsentKinds.AgentNames, Answer("give", 1, 2), Answer("withdraw", 1, 3)));
        f.WriteFolder("write-pending.json", JournalWithNames);
        await f.Service.StartAsync(Ct);
        f.Fs.File.ReadAllText(f.Fs.Path.Combine(f.Folder, "write-pending.json")).ShouldNotContain("sliceId");
    }

    [Fact]
    public async Task Startup_NamesWithdrawnThenDeclined_StillFinished()
    {
        var f = new ConsentFixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)) + "," + Kind(ConsentKinds.AgentNames, Answer("give", 1, 2), Answer("withdraw", 1, 3), Answer("decline", 1, 4)));
        f.WriteFolder("salt.json", "s");
        f.WriteFolder(Path.Combine("names", "2026-12.jsonl"), "old name");
        await f.Service.StartAsync(Ct);
        NamesFolderExists(f).ShouldBeFalse();
    }

    [Fact]
    public async Task Startup_NamesGiven_NamesKept()
    {
        var f = new ConsentFixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)) + "," + Kind(ConsentKinds.AgentNames, Answer("give", 1, 2)));
        f.WriteFolder("salt.json", "s");
        f.WriteFolder(Path.Combine("names", "2026-12.jsonl"), "name");
        await f.Service.StartAsync(Ct);
        f.Fs.File.ReadAllText(f.Fs.Path.Combine(f.Folder, "names", "2026-12.jsonl")).ShouldBe("name");
    }

    [Fact]
    public async Task Startup_NamesNeverAnswered_UnreadableJournalKept()
    {
        var f = new ConsentFixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)) + "," + Kind(ConsentKinds.AgentNames, Answer("decline", 1, 2)));
        f.WriteFolder("salt.json", "s");
        f.WriteFolder("write-pending.json", "{ unreadable");
        f.Fs.File.SetLastWriteTimeUtc(f.Fs.Path.Combine(f.Folder, "write-pending.json"), new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        await f.Service.StartAsync(Ct);
        f.Fs.File.ReadAllText(f.Fs.Path.Combine(f.Folder, "write-pending.json")).ShouldBe("{ unreadable");
    }

    [Fact]
    public async Task Startup_NamesWithdrawnNothingLeft_WritesNothing()
    {
        var f = new ConsentFixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)) + "," + Kind(ConsentKinds.AgentNames, Answer("give", 1, 2), Answer("withdraw", 1, 3)));
        f.WriteFolder("salt.json", "s");
        var before = f.AllFiles();
        await f.Service.StartAsync(Ct);
        f.AllFiles().ShouldBe(before);
    }

    [Fact]
    public async Task Startup_NamesWithdrawnForeignFileInNamesFolder_KeptAndStartupFinishes()
    {
        var f = NamesWithdrawnWithNamesLeft();
        f.WriteFolder(Path.Combine("names", "notes.txt"), "mine");
        await f.Service.StartAsync(Ct);
        f.Fs.File.ReadAllText(f.Fs.Path.Combine(f.Folder, "names", "notes.txt")).ShouldBe("mine");
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "names", "2026-12.jsonl")).ShouldBeFalse();
    }

    [Fact]
    public async Task Startup_PendingClearAndNamesWithdrawal_BothFinished()
    {
        var f = NamesWithdrawnWithNamesLeft();
        f.WriteFolder("2026-12.jsonl", "row");
        f.WriteRoot("snapshots.clear-pending", "x");
        await f.Service.StartAsync(Ct);
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Root, "snapshots.clear-pending")).ShouldBeFalse();
        NamesFolderExists(f).ShouldBeFalse();
    }

    [Fact]
    public async Task Startup_NamesDeleteFails_RecoveryStillRunsLogsTypeOnlyAndNextStartFinishes()
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        f.WriteFolder(Path.Combine("names", "2026-12.jsonl"), "old name");
        f.Rows.Hooked!.BeforeDelete = path =>
        {
            if (path.Contains("names", StringComparison.Ordinal))
            {
                throw new IOException("delete failed: " + path);
            }
        };

        // The withdrawal is recorded, then the delete fails: the unfinished state of the issue.
        await Should.ThrowAsync<IOException>(() => f.Service.WithdrawAsync(ConsentKinds.AgentNames, Ct));
        Actions(f, ConsentKinds.AgentNames).ShouldBe("give,withdraw");
        f.WriteFolder("index.json", "{\"schemaVersion\":1,\"entries\":{\"orphan\":{\"month\":\"2026-12\"}},\"sessions\":{}}");
        var logger = new ListLogger<ConsentService>();
        var service = new ConsentService(f.Store, f.Reader, f.Snapshots, f.Catalogue, f.Clock, logger: logger);

        await service.StartAsync(Ct);

        f.Fs.File.ReadAllText(f.Fs.Path.Combine(f.Folder, "index.json")).ShouldNotContain("orphan");
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Folder, "names", "2026-12.jsonl")).ShouldBeTrue();
        var warning = logger.Entries.ShouldHaveSingleItem();
        warning.Level.ShouldBe(Microsoft.Extensions.Logging.LogLevel.Warning);
        warning.Properties["ExceptionType"].ShouldBe(nameof(IOException));
        warning.Exception.ShouldBeNull();
        logger.AllText().ShouldAllBe(text => !text.Contains("2026-12", StringComparison.Ordinal) && !text.Contains(f.Root, StringComparison.Ordinal));

        f.Rows.Hooked!.BeforeDelete = null;
        await service.StartAsync(Ct);
        NamesFolderExists(f).ShouldBeFalse();
    }

    [Fact]
    public async Task ConsentsJson_ParallelAnswers_NoAnswerLost()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        var tasks = Enumerable.Range(0, 12).Select(i => Task.Run(() => i % 2 == 0
            ? f.Service.DeclineAsync(ConsentKinds.UsageHistory, Ct)
            : f.Service.DeclineAsync(ConsentKinds.AgentNames, Ct))).ToArray();
        await Task.WhenAll(tasks);
        Answers(f, ConsentKinds.UsageHistory).Count.ShouldBe(7);
        Answers(f, ConsentKinds.AgentNames).Count.ShouldBe(6);
    }

    [Fact]
    public async Task ConsentsJson_ParallelGiveAndWithdraw_StateFollowsLastAnswer()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        await Task.WhenAll(Task.Run(() => f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct)), Task.Run(() => f.Service.GiveAsync(ConsentKinds.UsageHistory, Ct)));
        var actions = Actions(f, ConsentKinds.UsageHistory).Split(',');
        actions.Length.ShouldBe(3);
        actions.ShouldContain("withdraw");
        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(actions[^1] == "give" ? ConsentState.Given : ConsentState.Withdrawn);
        f.Fs.Directory.Exists(f.Folder).ShouldBe(actions[^1] == "give");
    }
}

public sealed class ConsentServiceOrderTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    [Fact]
    public async Task ConsentsJson_WriteOrder_EmptyTempThenAclThenContentThenReplace()
    {
        var f = new ConsentFixture();
        long? lengthAtAcl = null;
        f.Files.OnRestrict = file => lengthAtAcl = f.Fs.FileInfo.New(file).Length;
        long? lengthAtReplace = null;
        f.Rows.Hooked!.BeforeMove = (src, dest) =>
        {
            if (dest.EndsWith("consents.json", StringComparison.Ordinal))
            {
                lengthAtReplace = f.Fs.FileInfo.New(src).Length;
            }
        };
        await f.Service.DeclineAsync(ConsentKinds.UsageHistory, Ct);
        lengthAtAcl.ShouldBe(0);
        (lengthAtReplace ?? 0).ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Startup_UnreadableFile_RenamedOnlyWhileTheStoreLockIsHeld()
    {
        var f = new ConsentFixture();
        f.WriteRoot("consents.json", "{ not json");
        var lockExistedAtRename = false;
        f.Rows.Hooked!.BeforeMove = (src, dest) =>
        {
            if (src.EndsWith("consents.json", StringComparison.Ordinal))
            {
                lockExistedAtRename = f.Fs.File.Exists(f.LockPathOf());
            }
        };
        await f.Service.StartAsync(Ct);
        lockExistedAtRename.ShouldBeTrue();
        f.AsideFiles().Count.ShouldBe(1);
    }

    [Fact]
    public async Task ConsentStore_TransientReadFailure_IsRetriedAndFileNotRenamedAside()
    {
        var f = new ConsentFixture();
        f.Seed(ConsentFixture.Kind(ConsentKinds.UsageHistory, ConsentFixture.Answer("give", 1, 1)));
        var failures = 0;
        f.Rows.Hooked!.BeforeReadAllText = path =>
        {
            if (path.EndsWith("consents.json", StringComparison.Ordinal) && failures++ == 0)
            {
                throw new IOException("sharing violation");
            }
        };
        await f.Service.StartAsync(Ct);
        f.AsideFiles().ShouldBeEmpty();
        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.Given);
    }
}

internal static class FixtureExtensions
{
    public static string LockPathOf(this ConsentFixture f) => f.Rows.LockPath;
}
