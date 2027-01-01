using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.UsageHistory;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.UsageHistory;

public sealed class UsageHistoryRulesTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly ClearMarkerRead NoMarker = new(ClearMarkerState.Missing, null);
    private static readonly ClearMarkerRead Marker = new(ClearMarkerState.Ok, Start);
    private static readonly ConsentCatalogue Catalogue = new(new Dictionary<string, int>
    {
        [ConsentKinds.UsageHistory] = 2,
        [ConsentKinds.AgentNames] = 3,
    });

    private int _rows;

    /// <summary>Answers from a list such as "give,withdraw", one minute apart, each of the given text version.</summary>
    private static List<ConsentAnswer> Answers(string actions, int version = 1, int firstMinute = 0) =>
        [.. actions.Split(',', StringSplitOptions.RemoveEmptyEntries).Select((action, index) =>
            new ConsentAnswer(Enum.Parse<ConsentAction>(action, true), version, Start.AddMinutes(firstMinute + index)))];

    private ContributionRecord Row(string day) => new()
    {
        ContributionId = "c" + _rows++,
        Source = "claude",
        SessionId = "s1",
        Day = DateOnly.ParseExact(day, "yyyy-MM-dd"),
        ProjectHash = new string('a', 64),
        SaltId = "salt-1",
        ReadKind = ReadKind.Complete,
        SchemaVersion = 1,
    };

    private static FolderFlags Flags() => new(true, false, false, false)
    {
        DataRootNetwork = true,
        NeedsOwnSessionsConfirmation = true,
    };

    private static UsageHistoryFileFacts Facts(
        string history = "give",
        string agentNames = "",
        IReadOnlyList<AsideFileFact>? aside = null,
        bool folder = true,
        bool salt = true,
        bool namesHeld = false,
        long bytes = 4096) =>
        new(Answers(history), Answers(agentNames, firstMinute: 100), aside ?? [], bytes, namesHeld, salt, folder, "data-root", Flags());

    private UsageHistoryInputs Inputs(
        UsageHistoryFileFacts? facts = null,
        ConsentState state = ConsentState.Given,
        ConsentState names = ConsentState.NotAsked,
        ClearMarkerRead? before = null,
        ClearMarkerRead? after = null,
        SnapshotRead? read = null,
        bool noRows = false,
        int? held = null,
        bool hasher = true,
        ClearedAtRead? clearedAt = null,
        bool gate = true) =>
        new(
            state,
            names,
            before ?? NoMarker,
            after ?? NoMarker,
            noRows ? null : read ?? new SnapshotRead([Row("2026-10-05")], [], SnapshotHealth.Ok),
            held,
            hasher,
            clearedAt ?? new ClearedAtRead(ClearedAtState.Ok, Start),
            gate,
            facts ?? Facts());

    private static string Json(UsageHistoryDto dto) => JsonSerializer.Serialize(dto, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private static ClearMarkerRead MarkerOf(bool present) => present ? Marker : NoMarker;

    [Fact]
    public void Compose_GivenHealthyStore_MapsEveryField()
    {
        var read = new SnapshotRead(
            [Row("2026-10-05"), Row("2026-11-02")],
            [new NameRecord("c0", NameKinds.Skill, "sentinel", 2)],
            SnapshotHealth.Ok);
        var facts = Facts(history: "give", agentNames: "give", aside: [new AsideFileFact("consents.unreadable-1.json", 812)], namesHeld: true, bytes: 345678);

        var dto = UsageHistoryRules.Compose(Inputs(facts, names: ConsentState.Given, read: read, held: 2), Catalogue);

        dto.UsageHistory.ShouldBe("given");
        dto.AgentNames.ShouldBe("given");
        dto.ClearPending.ShouldBeFalse();
        dto.StoreUnreadable.ShouldBeFalse();
        dto.HeldSessions.ShouldBe(2);
        dto.ProjectKey.ShouldBe("present");
        dto.Summary.ShouldNotBeNull();
        dto.Summary.Rows.ShouldBe(2);
        dto.Summary.NameRows.ShouldBe(1);
        dto.Summary.Bytes.ShouldBe(345678);
        dto.Summary.NamesHeld.ShouldBeTrue();
        dto.AsideConsentFiles.ShouldBe([new AsideConsentFileDto("consents.unreadable-1.json", 812)]);
        dto.DataFolder.ShouldBe("data-root");
        dto.FolderFlags.ShouldBe(new FolderFlagsDto(true, false, true, false, false, true));
        dto.UsageHistoryText.Current.ShouldBe(2);
        dto.AgentNamesText.Current.ShouldBe(3);
        dto.Actions.Clear.ShouldBe(new ActionAvailabilityDto(true, null));
        dto.Actions.NewProjectKey.ShouldBe(new ActionAvailabilityDto(false, UsageHistoryCodes.ProjectKeyPresent));
        Json(dto).ShouldNotContain("sentinel");
    }

    [Fact]
    public void Compose_RowsNotRead_RowFieldsNullBytesAndNamesHeldKept()
    {
        var facts = Facts(namesHeld: true, bytes: 777);

        var dto = UsageHistoryRules.Compose(Inputs(facts, noRows: true), Catalogue);

        dto.ClearPending.ShouldBeFalse();
        dto.Summary.ShouldNotBeNull();
        dto.Summary.Months.ShouldBeNull();
        dto.Summary.EarliestDay.ShouldBeNull();
        dto.Summary.Rows.ShouldBeNull();
        dto.Summary.NameRows.ShouldBeNull();
        dto.Summary.Bytes.ShouldBe(777);
        dto.Summary.NamesHeld.ShouldBeTrue();
    }

    [Fact]
    public void Compose_Summary_MonthsAreDistinctRowMonthsAndEarliestDayIsSmallest()
    {
        var read = new SnapshotRead(
            [Row("2026-11-20"), Row("2026-10-20"), Row("2026-10-05"), Row("2025-10-30")], [], SnapshotHealth.Ok);

        var summary = UsageHistoryRules.Compose(Inputs(read: read), Catalogue).Summary;

        summary.ShouldNotBeNull();
        summary.Rows.ShouldBe(4);
        summary.Months.ShouldBe(3);
        summary.EarliestDay.ShouldBe(new DateOnly(2025, 10, 30));
    }

    [Fact]
    public void Compose_Summary_NoRowsGivesZeroRowsAndNoEarliestDay()
    {
        var read = new SnapshotRead([], [], SnapshotHealth.Ok);

        var summary = UsageHistoryRules.Compose(Inputs(read: read), Catalogue).Summary;

        summary.ShouldNotBeNull();
        summary.Rows.ShouldBe(0);
        summary.Months.ShouldBe(0);
        summary.EarliestDay.ShouldBeNull();
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("decline", null)]
    [InlineData("withdraw", null)]
    [InlineData("give", 1)]
    [InlineData("give,withdraw", 1)]
    public void Compose_GivenTextVersion_IsLatestGiveAndNullWithoutOne(string answers, int? expected)
    {
        var facts = Facts(history: answers);

        var dto = UsageHistoryRules.Compose(Inputs(facts), Catalogue);

        dto.UsageHistoryText.Given.ShouldBe(expected);
        dto.UsageHistoryText.Current.ShouldBe(2);
    }

    [Fact]
    public void Compose_GivenTextVersion_TakesTheLatestOfSeveralGives()
    {
        var older = Answers("give", version: 1);
        var newer = Answers("give", version: 2, firstMinute: 5);
        var facts = Facts() with { UsageHistoryAnswers = [.. older, .. newer] };

        UsageHistoryRules.Compose(Inputs(facts), Catalogue).UsageHistoryText.Given.ShouldBe(2);
    }

    [Fact]
    public void Compose_AgentNamesGivenVersion_IgnoresAnswersBeforeHistoryWithdrawal()
    {
        // The history was given and withdrawn at minutes 0 and 1; the agent-names give at minute 100 is after it, one at minute -5 is not.
        var before = Answers("give", version: 2, firstMinute: -5);
        var after = Answers("give", version: 3, firstMinute: 100);
        var history = Answers("give,withdraw");

        var onlyBefore = Facts() with { UsageHistoryAnswers = history, AgentNamesAnswers = before };
        var both = Facts() with { UsageHistoryAnswers = history, AgentNamesAnswers = [.. before, .. after] };

        UsageHistoryRules.Compose(Inputs(onlyBefore), Catalogue).AgentNamesText.Given.ShouldBeNull();
        UsageHistoryRules.Compose(Inputs(both), Catalogue).AgentNamesText.Given.ShouldBe(3);
    }

    [Fact]
    public void Compose_AgentNamesGivenVersion_NoHistoryWithdrawalCountsEveryAnswer()
    {
        var facts = Facts() with { AgentNamesAnswers = Answers("give", version: 3, firstMinute: -5) };

        UsageHistoryRules.Compose(Inputs(facts), Catalogue).AgentNamesText.Given.ShouldBe(3);
    }

    [Theory]
    [InlineData(true, false, true, false)]
    [InlineData(false, true, true, false)]
    [InlineData(true, true, true, false)]
    [InlineData(false, false, false, true)]
    public void Compose_ClearPending_StoreUnreadableFalse(bool markerBefore, bool markerAfter, bool pending, bool unreadable)
    {
        var read = new SnapshotRead([Row("2026-10-05")], [], SnapshotHealth.IndexUnreadable);

        var dto = UsageHistoryRules.Compose(Inputs(before: MarkerOf(markerBefore), after: MarkerOf(markerAfter), read: read), Catalogue);

        dto.ClearPending.ShouldBe(pending);
        dto.StoreUnreadable.ShouldBe(unreadable);
    }

    [Fact]
    public void Compose_ClearPending_UnreadableMarkerCountsAsPending()
    {
        var dto = UsageHistoryRules.Compose(Inputs(before: new ClearMarkerRead(ClearMarkerState.Unreadable, null)), Catalogue);

        dto.ClearPending.ShouldBeTrue();
        dto.Summary.ShouldBeNull();
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Compose_ClearPending_NoFiguresNoNames(bool markerBefore, bool markerAfter)
    {
        var read = new SnapshotRead([Row("2026-10-05")], [new NameRecord("c0", NameKinds.Agent, "sentinel", 1)], SnapshotHealth.Ok);
        var facts = Facts(aside: [new AsideFileFact("consents.unreadable-1.json", 812)], namesHeld: true);

        var dto = UsageHistoryRules.Compose(
            Inputs(facts, before: MarkerOf(markerBefore), after: MarkerOf(markerAfter), read: read, held: 4), Catalogue);

        var json = Json(dto);
        dto.ClearPending.ShouldBeTrue();
        dto.Summary.ShouldBeNull();
        dto.AsideConsentFiles.ShouldBeNull();
        dto.HeldSessions.ShouldBeNull();
        json.ShouldNotContain("heldSessions");
        json.ShouldNotContain("consents.unreadable");
        json.ShouldNotContain("sentinel");
        dto.UsageHistory.ShouldBe("given");
        dto.UsageHistoryText.Current.ShouldBe(2);
        dto.DataFolder.ShouldBe("data-root");
        dto.FolderFlags.DataRootConfigured.ShouldBeTrue();
        dto.ProjectKey.ShouldBe("present");
        dto.Actions.Clear.ShouldBe(new ActionAvailabilityDto(true, null));
        dto.Actions.NewProjectKey.ShouldBe(new ActionAvailabilityDto(false, UsageHistoryCodes.ClearNotFinished));
    }

    [Theory]
    [InlineData(true, true, "present")]
    [InlineData(false, false, "missing")]
    [InlineData(true, false, "unreadable")]
    public void Compose_ProjectKey_PresentMissingUnreadable(bool saltExists, bool hasher, string expected)
    {
        var dto = UsageHistoryRules.Compose(Inputs(Facts(salt: saltExists), hasher: hasher), Catalogue);

        dto.ProjectKey.ShouldBe(expected);
    }

    [Fact]
    public void Compose_AsideFiles_LeafNamesOrdinalOrder()
    {
        var facts = Facts(aside: [new AsideFileFact("b.json", 2), new AsideFileFact("C.json", 3), new AsideFileFact("a.json", 1)]);

        var dto = UsageHistoryRules.Compose(Inputs(facts), Catalogue);

        dto.AsideConsentFiles.ShouldNotBeNull();
        dto.AsideConsentFiles.Select(file => file.Name).ShouldBe(["C.json", "a.json", "b.json"]);
        dto.AsideConsentFiles.Select(file => file.Bytes).ShouldBe([3L, 1L, 2L]);
    }

    [Fact]
    public void Compose_HeldSessionsNull_OmittedFromJson()
    {
        var notYet = Json(UsageHistoryRules.Compose(Inputs(held: null), Catalogue));
        var zero = Json(UsageHistoryRules.Compose(Inputs(held: 0), Catalogue));

        notYet.ShouldNotContain("heldSessions");
        zero.ShouldContain("\"heldSessions\":0");
    }

    [Theory]
    [InlineData(false, ClearMarkerState.Missing, true, true, "ok", UsageHistoryCodes.HistoryNotRecording)]
    [InlineData(true, ClearMarkerState.Ok, true, true, "ok", UsageHistoryCodes.ClearNotFinished)]
    [InlineData(true, ClearMarkerState.Missing, true, true, "ok", UsageHistoryCodes.ProjectKeyPresent)]
    [InlineData(true, ClearMarkerState.Missing, true, false, "ok", UsageHistoryCodes.ProjectKeyUnreadable)]
    [InlineData(true, ClearMarkerState.Missing, false, false, "unreadable", UsageHistoryCodes.ClearTimeUnreadable)]
    [InlineData(true, ClearMarkerState.Missing, false, false, "unknown", null)]
    [InlineData(true, ClearMarkerState.Missing, false, false, "missing", null)]
    [InlineData(true, ClearMarkerState.Missing, false, false, "ok", null)]
    public void Compose_NewProjectKeyAvailability_FollowsStoreOrder(
        bool gate, ClearMarkerState marker, bool salt, bool hasher, string clearedAt, string? reason)
    {
        ClearedAtRead? cleared = clearedAt switch
        {
            "ok" => new ClearedAtRead(ClearedAtState.Ok, Start),
            "missing" => new ClearedAtRead(ClearedAtState.Missing, null),
            "unreadable" => new ClearedAtRead(ClearedAtState.Unreadable, null),
            _ => null,
        };
        var inputs = Inputs(Facts(salt: salt), before: new ClearMarkerRead(marker, null), hasher: hasher, gate: gate) with { ClearedAt = cleared };

        var dto = UsageHistoryRules.Compose(inputs, Catalogue);

        dto.UsageHistory.ShouldBe("given");
        dto.Actions.NewProjectKey.ShouldBe(new ActionAvailabilityDto(reason is null, reason));
    }

    [Theory]
    [InlineData("", false, false, false, UsageHistoryCodes.NothingToClear)]
    [InlineData("decline", false, false, false, UsageHistoryCodes.NothingToClear)]
    [InlineData("give,withdraw,decline", false, false, false, UsageHistoryCodes.NothingToClear)]
    [InlineData("give,decline", false, false, false, null)]
    [InlineData("give", true, false, false, null)]
    [InlineData("give", false, false, false, null)]
    [InlineData("", true, false, false, null)]
    [InlineData("give,withdraw", true, false, false, null)]
    [InlineData("give,withdraw", false, true, false, null)]
    [InlineData("give,withdraw", false, false, false, UsageHistoryCodes.NothingToClear)]
    [InlineData("", false, false, true, null)]
    [InlineData("decline", false, false, true, null)]
    [InlineData("give,withdraw", false, false, true, null)]
    public void Compose_ClearAvailability_FollowsTheClearRule(string answers, bool folder, bool aside, bool marker, string? reason)
    {
        // The row "give, folder holding only salt.json and cleared.json, no rows" is the second "give" row: rows are not needed.
        var asideFiles = aside ? new[] { new AsideFileFact("consents.unreadable-1.json", 5) } : [];
        var facts = Facts(history: answers, aside: asideFiles, folder: folder);

        var dto = UsageHistoryRules.Compose(
            Inputs(facts, state: ConsentState.Declined, before: MarkerOf(marker), read: new SnapshotRead([], [], SnapshotHealth.Ok)), Catalogue);

        dto.Actions.Clear.ShouldBe(new ActionAvailabilityDto(reason is null, reason));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Compose_ClearAvailability_WithdrawnWithAKeyLeftOrAnUnknownListing_IsAvailable(bool key, bool unknown)
    {
        var facts = Facts(history: "give,withdraw", folder: false) with { FolderKeyExists = key, HeldUnknown = unknown };

        var dto = UsageHistoryRules.Compose(
            Inputs(facts, state: ConsentState.Withdrawn, before: MarkerOf(false), read: new SnapshotRead([], [], SnapshotHealth.Ok)), Catalogue);

        dto.Actions.Clear.ShouldBe(new ActionAvailabilityDto(true, null));
    }

    [Fact]
    public void Compose_ClearAvailability_GivenWithOnlySaltAndClearedFiles_IsAvailableWithoutRows()
    {
        var dto = UsageHistoryRules.Compose(
            Inputs(Facts(history: "give", folder: true, bytes: 120), read: new SnapshotRead([], [], SnapshotHealth.Ok)), Catalogue);

        dto.Summary.ShouldNotBeNull();
        dto.Summary.Rows.ShouldBe(0);
        dto.Actions.Clear.ShouldBe(new ActionAvailabilityDto(true, null));
    }

    public static TheoryData<ClearResult, string?, string, string?, string?, string?> ClearAnswerRows => new()
    {
        { ClearResult.Done, null, "give", "done", null, null },
        { ClearResult.Done, "ok", "give,withdraw", "done", null, null },
        { ClearResult.DoneWithoutAccessRule, null, "give", "done-without-access-rule", null, null },
        { ClearResult.NothingToClear, null, "give,withdraw", UsageHistoryCodes.NothingToClear, null, null },
        { ClearResult.Failed, "ok", "give", null, UsageHistoryCodes.ClearNotFinished, "The Clear is not finished." },
        { ClearResult.Failed, "unreadable", "give", null, UsageHistoryCodes.ClearNotFinished, "The Clear is not finished." },
        { ClearResult.Failed, null, "give", null, UsageHistoryCodes.ClearNotFinished, "The Clear is not finished." },
        { ClearResult.Failed, "missing", "give", null, UsageHistoryCodes.ClearFailed, "Nothing was cleared. A file could not be changed." },
        { ClearResult.Failed, "missing", "", null, UsageHistoryCodes.ClearFailed, "Nothing was cleared. A file could not be changed." },
        { ClearResult.Failed, "missing", "give,withdraw", null, UsageHistoryCodes.WithdrawalNotFinished, "Your permission is withdrawn, but not everything is deleted yet. Choose Clear to try again. Session Insights also tries again at its next start." },
        { ClearResult.Failed, "missing", "give,withdraw,decline", null, UsageHistoryCodes.WithdrawalNotFinished, "Your permission is withdrawn, but not everything is deleted yet. Choose Clear to try again. Session Insights also tries again at its next start." },
        { ClearResult.Failed, "ok", "give,withdraw", null, UsageHistoryCodes.WithdrawalNotFinished, "Your permission is withdrawn, but not everything is deleted yet. Choose Clear to try again. Session Insights also tries again at its next start." },
        { ClearResult.Failed, "unreadable", "give,withdraw", null, UsageHistoryCodes.WithdrawalNotFinished, "Your permission is withdrawn, but not everything is deleted yet. Choose Clear to try again. Session Insights also tries again at its next start." },
        { ClearResult.Failed, null, "give,withdraw", null, UsageHistoryCodes.WithdrawalNotFinished, "Your permission is withdrawn, but not everything is deleted yet. Choose Clear to try again. Session Insights also tries again at its next start." },
        { ClearResult.Failed, "missing", "give,withdraw,give", null, UsageHistoryCodes.ClearFailed, "Nothing was cleared. A file could not be changed." },
    };

    [Theory]
    [MemberData(nameof(ClearAnswerRows))]
    public void ClearAnswer_EveryResultAndMarkerState_MapsAsTheTable(
        ClearResult result, string? marker, string answers, string? expectedResult, string? expectedCode, string? expectedDetail)
    {
        ClearMarkerRead? markerAfter = marker switch
        {
            "ok" => new ClearMarkerRead(ClearMarkerState.Ok, Start),
            "unreadable" => new ClearMarkerRead(ClearMarkerState.Unreadable, null),
            "missing" => NoMarker,
            _ => null,
        };

        // The predicate is the production helper, applied to an answer list: a copy here could drift from it unseen.
        var withdrawalRecorded = ClearAnswer.WithdrawalRecorded(Answers(answers));

        var answer = ClearAnswer.From(result, markerAfter, withdrawalRecorded);

        answer.ShouldBe(new ClearAnswer(expectedResult, expectedCode, expectedDetail));
    }

    public static TheoryData<NewProjectKeyResult, string?, string?, string?> ProjectKeyAnswerRows => new()
    {
        { NewProjectKeyResult.Created, "created", null, null },
        { NewProjectKeyResult.NotGiven, null, UsageHistoryCodes.HistoryNotRecording, "Usage history is not being recorded, so no project key can be started." },
        { NewProjectKeyResult.ClearPending, null, UsageHistoryCodes.ClearNotFinished, "The Clear is not finished." },
        { NewProjectKeyResult.SaltPresent, null, UsageHistoryCodes.ProjectKeyPresent, "There is already a project key." },
        { NewProjectKeyResult.SaltUnreadable, null, UsageHistoryCodes.ProjectKeyUnreadable, "The project key cannot be read, so no new key is started." },
        { NewProjectKeyResult.WatermarkUnreadable, null, UsageHistoryCodes.ClearTimeUnreadable, "The time of the last Clear cannot be read, so no new key is started." },
        { NewProjectKeyResult.FolderNotRestricted, null, UsageHistoryCodes.FolderNotRestricted, "The usage history folder could not be limited to your user account." },
        { NewProjectKeyResult.Failed, null, UsageHistoryCodes.ProjectKeyFailed, "A file could not be written. No project key was started; trying again is safe." },
    };

    [Theory]
    [MemberData(nameof(ProjectKeyAnswerRows))]
    public void ProjectKeyAnswer_EveryResult_MapsAsTheTable(NewProjectKeyResult result, string? expectedResult, string? expectedCode, string? expectedDetail)
    {
        // The table holds every value of the enum: a ninth value must be added to it on purpose.
        ProjectKeyAnswerRows.Select(row => row.Data.Item1).ShouldBe(Enum.GetValues<NewProjectKeyResult>(), ignoreOrder: true);

        ProjectKeyAnswer.From(result).ShouldBe(new ProjectKeyAnswer(expectedResult, expectedCode, expectedDetail));
    }

    [Fact]
    public void ProjectKeyAnswer_EveryEnumValueMapped()
    {
        var answers = Enum.GetValues<NewProjectKeyResult>().Select(ProjectKeyAnswer.From).ToList();

        answers.Count.ShouldBe(8);
        answers.Count(answer => answer.Result is not null).ShouldBe(1, "one success");
        var codes = answers.Select(answer => answer.Code).OfType<string>().ToList();
        codes.Count.ShouldBe(7, "seven refusals");
        codes.Distinct().Count().ShouldBe(7, "no two refusals share a code");
        var known = typeof(UsageHistoryCodes).GetFields().Where(field => field.IsLiteral).Select(field => (string)field.GetRawConstantValue()!).ToList();
        codes.ShouldAllBe(code => known.Contains(code));
        answers.ShouldAllBe(answer => (answer.Code == null) == (answer.Detail == null));
        answers.Select(answer => answer.Detail).OfType<string>().ShouldAllBe(detail => !detail.Contains('/') && !detail.Contains('\\') && !detail.Contains(".json"));
    }
}
