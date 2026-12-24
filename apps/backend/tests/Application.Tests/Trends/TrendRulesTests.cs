using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.Trends;
using SessionInsights.Domain.Sessions;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.Trends;

public sealed class TrendRulesTests
{
    private static readonly string ProjectA = new('a', 64);
    private static readonly string ProjectB = new('b', 64);
    private static readonly DateOnly Today = new(2026, 12, 23);

    private int _rows;

    private ContributionRecord Row(
        string day, string session = "s1", string source = "claude", string? model = "m1", long? input = 10, string? total = null,
        string? project = null, string salt = "salt-1") => new()
    {
        ContributionId = "c" + _rows++,
        Source = source,
        SessionId = session,
        Day = DateOnly.ParseExact(day, "yyyy-MM-dd"),
        Model = model,
        SessionTotalKind = total,
        InputTokens = input,
        ProjectHash = project ?? ProjectA,
        SaltId = salt,
        ReadKind = ReadKind.Complete,
        SchemaVersion = 1,
    };

    private static TrendFigures Build(IReadOnlyList<ContributionRecord> rows, TrendFilter? filter = null, params Session[] sessions) =>
        TrendRules.Build(rows, filter ?? new TrendFilter(), sessions, Today);

    private static Session OnDisk(string id, string? project, SessionSource source = SessionSource.Claude, int lastActivityDay = 1) => new()
    {
        Id = id,
        Source = source,
        Project = project,
        LastActivityAt = new DateTimeOffset(2026, 12, lastActivityDay, 0, 0, 0, TimeSpan.Zero),
    };

    [Theory]
    [InlineData("2025-12-29", "2026-W01")]
    [InlineData("2027-01-01", "2026-W53")]
    public void Build_AroundNewYear_UsesTheIsoYear(string day, string week)
    {
        var figures = TrendRules.Build([Row(day)], new TrendFilter(), [], DateOnly.ParseExact(day, "yyyy-MM-dd"));

        figures.Sources.Single().Weeks.Single().Week.ShouldBe(week);
    }

    [Fact]
    public void Build_TwoSources_AreNeverSummed()
    {
        var figures = Build([Row("2026-12-21", input: 1), Row("2026-12-21", source: "copilot", input: 2)]);

        figures.Sources.Select(s => (s.Source, s.Weeks.Single().InputTokens)).ShouldBe([("claude", 1L), ("copilot", 2L)]);
    }

    [Fact]
    public void Build_SessionTotals_CountAsSessionsAndAreNotSummed()
    {
        var week = Build([
            Row("2026-12-21", input: 5),
            Row("2026-12-21", input: 100, total: "model:m1"),
            Row("2026-12-21", session: "only-a-model-total", input: 100, total: "model:m1"),
            Row("2026-12-21", session: "other-model", model: "m2", input: 100, total: "model:m2"),
            Row("2026-12-21", session: "only-a-request-total", model: null, input: 100, total: "premium-requests"),
        ]).Sources.Single().Weeks.Single();

        week.Sessions.ShouldBe(4);
        week.InputTokens.ShouldBe(5);
        week.Models.ShouldBe([new TrendModelDto("m1", 5, 2), new TrendModelDto("m2", null, 1)]);
    }

    [Fact]
    public void Build_Sums_CountEveryRowOnceAndReasoningNotInModelTokens()
    {
        var row = Row("2026-12-21", input: 1) with
        {
            OutputTokens = 2, CacheReadTokens = 3, CacheWriteTokens = 4, ReasoningTokens = 2,
            ToolCalls = 5, ToolFailures = 1, SkillInvocations = 2, SubagentInvocations = 0,
        };

        var week = Build([row, Row("2026-12-22", session: "s2", input: null) with { ToolCalls = 1, SkillInvocations = 0 }])
            .Sources.Single().Weeks.Single();

        week.InputTokens.ShouldBe(1);
        week.ReasoningTokens.ShouldBe(2);
        week.Models.ShouldBe([new TrendModelDto("m1", 10, 2)]);
        week.ToolCalls.ShouldBe(6);
        week.ToolFailures.ShouldBe(1);
        week.SkillInvocations.ShouldBe(2);
        week.SessionsWithSkills.ShouldBe(1);
        week.SubagentInvocations.ShouldBe(0);
        week.SessionsWithSubagents.ShouldBe(0);
    }

    [Fact]
    public void Build_OnlyNulls_GivesNull()
    {
        var week = Build([Row("2026-12-21", input: null)]).Sources.Single().Weeks.Single();

        week.InputTokens.ShouldBeNull();
        week.ToolCalls.ShouldBeNull();
        week.SkillInvocations.ShouldBeNull();
        week.SessionsWithSkills.ShouldBeNull();
        week.SubagentInvocations.ShouldBeNull();
        week.SessionsWithSubagents.ShouldBeNull();
    }

    [Fact]
    public void Build_Hooks_AreSummedPerWeekAndSourceFromSlicesOnly()
    {
        var figures = Build([
            Row("2026-12-14") with { Hooks = 7, HookFailures = 2 },
            Row("2026-12-21") with { Hooks = 3, HookFailures = 1 },
            Row("2026-12-22", session: "s2", model: null) with { Hooks = 4, HookFailures = 0 },
            Row("2026-12-22", model: null) with { Hooks = null, HookFailures = null },
            Row("2026-12-22", total: "model:m1") with { Hooks = 100, HookFailures = 100 },
            Row("2026-12-22", source: "copilot") with { Hooks = 20, HookFailures = 5 },
        ]);

        figures.Sources.SelectMany(s => s.Weeks.Select(w => (s.Source, w.Week, w.Hooks, w.HookFailures))).ShouldBe([
            ("claude", "2026-W51", 7L, 2L),
            ("claude", "2026-W52", 7L, 1L),
            ("copilot", "2026-W52", 20L, 5L),
        ]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0L)]
    public void Build_Hooks_KeepNotKnownApartFromNone(long? stored)
    {
        var week = Build([Row("2026-12-21") with { Hooks = stored, HookFailures = stored }]).Sources.Single().Weeks.Single();

        week.Hooks.ShouldBe(stored);
        week.HookFailures.ShouldBe(stored);
    }

    [Fact]
    public void Build_TokensWithoutModelName_AreOneEntryAndModelsAddUp()
    {
        var week = Build([
            Row("2026-12-21", input: 10),
            Row("2026-12-21", session: "s2", model: null, input: 3),
            Row("2026-12-21", session: "s3", model: "", input: 4),
        ]).Sources.Single().Weeks.Single();

        week.Models.ShouldBe([new TrendModelDto("m1", 10, 1), new TrendModelDto(null, 7, 2)]);
        week.Models.Sum(m => m.Tokens).ShouldBe(week.InputTokens);
    }

    [Fact]
    public void Build_CountersWithoutModelOrTokens_GiveNoModelEntry()
    {
        var week = Build([Row("2026-12-21", source: "copilot", model: null, input: null) with { ToolCalls = 2 }])
            .Sources.Single().Weeks.Single();

        week.Models.ShouldBeEmpty();
        week.ToolCalls.ShouldBe(2);
        week.Sessions.ShouldBe(1);
    }

    [Fact]
    public void Build_WeekWithoutRows_IsListedWithEveryFigureNull()
    {
        var weeks = Build([Row("2026-12-07"), Row("2026-12-21")]).Sources.Single().Weeks;

        weeks.Select(w => w.Week).ShouldBe(["2026-W50", "2026-W51", "2026-W52"]);
        var gap = weeks[1];
        gap.Models.ShouldBeEmpty();
        gap.ShouldBe(new TrendWeekDto("2026-W51", true, null, null, null, null, null, null, gap.Models, null, null, null, null, null, null, null, null, null));
    }

    [Theory]
    // from, to, week asked for, complete
    [InlineData(null, null, "2026-W51", true)]
    [InlineData("2026-12-14", "2026-12-20", "2026-W51", true)]
    [InlineData("2026-12-15", null, "2026-W51", false)]
    [InlineData(null, "2026-12-19", "2026-W51", false)]
    [InlineData(null, null, "2026-W52", false)]
    public void Build_Complete_NeedsAllSevenDaysInRangeAndASundayBeforeToday(string? from, string? to, string week, bool complete)
    {
        var filter = new TrendFilter(Parse(from), Parse(to));

        var weeks = Build([Row("2026-12-16"), Row("2026-12-22")], filter).Sources.Single().Weeks;

        weeks.Single(w => w.Week == week).Complete.ShouldBe(complete);
    }

    [Fact]
    public void Build_WideRange_StartsAtTheFirstStoredDayAndEndsToday()
    {
        var filter = new TrendFilter(new DateOnly(1, 1, 1), new DateOnly(9999, 12, 31));

        var source = Build([Row("2026-12-16")], filter).Sources.Single();

        source.HistoryFrom.ShouldBe(new DateOnly(2026, 12, 16));
        source.Weeks.Select(w => w.Week).ShouldBe(["2026-W51", "2026-W52"]);
    }

    [Fact]
    public void Build_Range_LeavesOutRowsOfTheSameWeekOutsideIt()
    {
        var week = Build([Row("2026-12-14", input: 1), Row("2026-12-16", input: 2)], new TrendFilter(new DateOnly(2026, 12, 15), new DateOnly(2026, 12, 20)))
            .Sources.Single().Weeks.Single();

        week.InputTokens.ShouldBe(2);
    }

    [Fact]
    public void Build_RangeBeforeTheHistory_HasNoWeeks()
    {
        var source = Build([Row("2026-12-16")], new TrendFilter(To: new DateOnly(2026, 1, 1))).Sources.Single();

        source.Weeks.ShouldBeEmpty();
    }

    [Fact]
    public void Build_SourceFilter_LeavesOneSource()
    {
        var figures = Build([Row("2026-12-21"), Row("2026-12-21", source: "copilot")], new TrendFilter(Source: "copilot"));

        figures.Sources.Single().Source.ShouldBe("copilot");
    }

    [Fact]
    public void Build_ProjectWithNewSalt_ListsTheOtherKeyRangesAndLeavesThoseWeeksNull()
    {
        var figures = Build(
            [
                Row("2026-12-01", project: ProjectB, salt: "old"),
                Row("2026-12-09", project: ProjectB, salt: "old"),
                Row("2026-12-16", salt: "new"),
            ],
            new TrendFilter(Project: ProjectA.ToUpperInvariant()));

        var source = figures.Sources.Single();
        source.HistoryFrom.ShouldBe(new DateOnly(2026, 12, 1));
        source.OtherProjectKeys.ShouldBe([new DayRangeDto(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 9))]);
        source.Weeks.Select(w => w.Sessions).ShouldBe([null, null, 1, null]);
    }

    [Fact]
    public void Build_UnknownProject_HasNoSources()
    {
        Build([Row("2026-12-21")], new TrendFilter(Project: ProjectB)).Sources.ShouldBeEmpty();
    }

    [Fact]
    public void Build_HarnessSessions_CountActivationAndInvocationOnly()
    {
        var week = Build([
            Row("2026-12-21") with { HarnessUsed = true },
            Row("2026-12-21", session: "s2") with { HarnessUsed = true },
            Row("2026-12-21", session: "s3"),
            Row("2026-12-21") with { HarnessUsed = true },
        ]).Sources.Single().Weeks.Single();

        week.HarnessSessions.ShouldBe(2);
    }

    [Fact]
    public void Build_Projects_AreNamedFromSessionsOnDisk()
    {
        var figures = Build(
            [
                Row("2026-12-16", session: "S1"),
                Row("2026-12-21", session: "gone"),
                Row("2026-12-09", session: "gone-too", project: ProjectB),
                Row("2026-12-09", session: "no-folder", project: new string('c', 64)),
            ],
            null,
            OnDisk("s1", "checkout-service"),
            OnDisk("no-folder", null));

        var project = figures.Projects.Single();
        (project.Id, project.Name, project.From).ShouldBe((ProjectA, "checkout-service", new DateOnly(2026, 12, 16)));
        project.Sessions.ShouldBe([new SourceSessionsDto("claude", 2)]);
        figures.SessionsWithoutProjectName.ShouldBe([new SourceSessionsDto("claude", 2)]);
    }

    [Fact]
    public void Build_OneHashWithTwoNames_UsesTheNewestSession()
    {
        var figures = Build(
            [Row("2026-12-16"), Row("2026-12-21", session: "s2")],
            null,
            OnDisk("s2", "App", lastActivityDay: 20),
            OnDisk("s1", "app", lastActivityDay: 10));

        figures.Projects.Single().Name.ShouldBe("App");
    }

    [Fact]
    public void Build_TwoFoldersWithOneName_StayTwoProjects()
    {
        var figures = Build(
            [Row("2026-12-16"), Row("2026-12-21", session: "s2", project: ProjectB)],
            null,
            OnDisk("s1", "app"),
            OnDisk("s2", "app"));

        figures.Projects.Select(p => p.Id).ShouldBe([ProjectA, ProjectB]);
    }

    [Fact]
    public void Build_Projects_FollowTheSourceFilterOnly()
    {
        var figures = Build(
            [Row("2026-12-16"), Row("2026-12-21", session: "s2", source: "copilot", project: ProjectB)],
            new TrendFilter(From: new DateOnly(2026, 12, 21), Source: "claude", Project: ProjectB),
            OnDisk("s1", "one"),
            OnDisk("s2", "two", SessionSource.Copilot));

        figures.Projects.Select(p => p.Name).ShouldBe(["one"]);
    }

    [Fact]
    public void Build_OneProjectInBothSources_CountsSessionsPerSource()
    {
        var figures = Build(
            [
                Row("2026-12-16"),
                Row("2026-12-17", session: "c1", source: "copilot"),
                Row("2026-12-18", session: "c2", source: "copilot"),
                Row("2026-12-18", session: "gone", project: ProjectB),
                Row("2026-12-18", session: "gone", source: "copilot", project: ProjectB),
            ],
            null,
            OnDisk("s1", "app"),
            OnDisk("c1", "app", SessionSource.Copilot));

        var json = JsonSerializer.Serialize(new { figures.Projects, figures.SessionsWithoutProjectName }, JsonSerializerOptions.Web);

        json.ShouldBe(
            "{\"projects\":[{\"id\":\"" + ProjectA + "\",\"name\":\"app\",\"from\":\"2026-12-16\","
            + "\"sessions\":[{\"source\":\"claude\",\"sessions\":1},{\"source\":\"copilot\",\"sessions\":2}]}],"
            + "\"sessionsWithoutProjectName\":[{\"source\":\"claude\",\"sessions\":1},{\"source\":\"copilot\",\"sessions\":1}]}");
    }

    private static DateOnly? Parse(string? day) => day is null ? null : DateOnly.ParseExact(day, "yyyy-MM-dd");
}
