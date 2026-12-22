using System;
using System.Collections.Generic;
using System.Linq;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.Trends;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.Trends;

public sealed class NameRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 23);

    [Fact]
    public void Build_NameRows_AreJoinedThroughTheSliceAndOrdered()
    {
        var source = Build(
            [Slice("c1", "s1", skills: 3), Slice("c2", "s2", skills: 3)],
            [Skill("c1", "b", 2), Skill("c2", "b", 1), Skill("c1", "c", 1), Skill("c2", "a", 1), Skill("gone", "orphan", 9)]).Single();

        source.Sessions.ShouldBe(2);
        var skill = Kind(source, "skill");
        skill.Invocations.ShouldBe(6);
        skill.Names.ShouldBe([new NamedUsageDto("b", 3, 2), new NamedUsageDto("a", 1, 1), new NamedUsageDto("c", 1, 1)]);
    }

    [Fact]
    public void Build_NameOnTwoSlicesOfOneSession_CountsTheSessionOnce()
    {
        var source = Build(
            [Slice("c1", "s1", day: new DateOnly(2026, 12, 15), skills: 2), Slice("c2", "s1", skills: 3)],
            [Skill("c1", "a", 2), Skill("c2", "a", 3)]).Single();

        source.Sessions.ShouldBe(1);
        Kind(source, "skill").Names.ShouldBe([new NamedUsageDto("a", 5, 1)]);
    }

    [Fact]
    public void Build_UnknownAndEmptyName_AreOneEntryWithoutAName()
    {
        var source = Build(
            [Slice("c1", "s1", skills: 4), Slice("c2", "s2")],
            [Skill("c1", "unknown", 1), Skill("c2", "", 2), Skill("c1", "a", 3)]).Single();

        Kind(source, "skill").Names.ShouldBe([new NamedUsageDto("a", 3, 1), new NamedUsageDto(null, 3, 2)]);
    }

    [Fact]
    public void Build_ClaudeAndCopilot_AreNeverAddedUp()
    {
        var sources = Build(
            [Slice("c1", "s1", skills: 1), Slice("c2", "s1", "copilot", skills: 2)],
            [Skill("c1", "a", 1), Skill("c2", "a", 2)]);

        sources.Select(s => s.Source).ShouldBe(["claude", "copilot"]);
        Kind(sources[0], "skill").Names.ShouldBe([new NamedUsageDto("a", 1, 1)]);
        Kind(sources[1], "skill").Names.ShouldBe([new NamedUsageDto("a", 2, 1)]);
    }

    [Fact]
    public void Build_Plugins_ClaudeDoesNotRecordThemAndCopilotDoes()
    {
        var sources = Build(
            [Slice("c1", "s1"), Slice("c2", "s2", "copilot")],
            [new NameRecord("c1", "plugin", "stray", 1), new NameRecord("c1", "agent", "other-kind", 1)]);

        sources[0].Kinds.Select(k => k.Kind).ShouldBe(["skill", "subagent", "plugin"]);
        Kind(sources[0], "plugin").Names.ShouldBeNull();
        Kind(sources[0], "skill").Names.ShouldBeEmpty();
        Kind(sources[1], "plugin").Names.ShouldBeEmpty();

        var withPlugin = Build([Slice("c2", "s2", "copilot", skills: 1)], [new NameRecord("c2", "plugin", "p", 1)]).Single();
        Kind(withPlugin, "plugin").Names.ShouldBe([new NamedUsageDto("p", 1, 1)]);
        Kind(withPlugin, "plugin").Invocations.ShouldBeNull();
    }

    [Fact]
    public void Build_Counters_SumTheSlicesInRangeAndStayNullWithoutAValue()
    {
        var source = Build(
            [Slice("c1", "s1", skills: 2), Slice("t1", "s2", skills: 50) with { SessionTotalKind = "per-model" }],
            []).Single();

        source.Sessions.ShouldBe(2);
        Kind(source, "skill").Invocations.ShouldBe(2);
        Kind(source, "subagent").Invocations.ShouldBeNull();
    }

    [Fact]
    public void Build_Range_UsesTheDaysInRangeUpToToday()
    {
        var rows = new[]
        {
            Slice("before", "s1", day: new DateOnly(2026, 12, 13), skills: 1),
            Slice("in", "s2", day: new DateOnly(2026, 12, 14), skills: 1),
            Slice("after", "s3", day: new DateOnly(2026, 12, 21), skills: 1),
            Slice("future", "s4", day: Today.AddDays(1), skills: 1),
        };
        NameRecord[] names = [Skill("before", "before", 1), Skill("in", "in", 1), Skill("after", "after", 1), Skill("future", "future", 1)];

        var week = NameRules.Build(rows, names, new TrendFilter(new DateOnly(2026, 12, 14), new DateOnly(2026, 12, 20)), Today).Single();
        var open = NameRules.Build(rows, names, new TrendFilter(new DateOnly(2026, 12, 14)), Today).Single();

        week.Sessions.ShouldBe(1);
        Kind(week, "skill").Names!.Select(n => n.Name).ShouldBe(["in"]);
        Kind(open, "skill").Names!.Select(n => n.Name).ShouldBe(["after", "in"]);
    }

    [Fact]
    public void Build_SourceAndProjectFilter_LeaveOutTheOtherRows()
    {
        var other = new string('b', 64);
        ContributionRecord[] rows = [Slice("c1", "s1"), Slice("c2", "s2") with { ProjectHash = other }, Slice("c3", "s3", "copilot")];
        NameRecord[] names = [Skill("c1", "mine", 1), Skill("c2", "theirs", 1), Skill("c3", "copilot-only", 1)];

        var source = NameRules.Build(rows, names, new TrendFilter(Source: "Claude", Project: new string('A', 64)), Today).Single();

        source.Source.ShouldBe("claude");
        source.Sessions.ShouldBe(1);
        Kind(source, "skill").Names!.Select(n => n.Name).ShouldBe(["mine"]);
    }

    [Fact]
    public void Build_NoRowInRange_ListsNoSource() =>
        NameRules.Build([Slice("c1", "s1")], [], new TrendFilter(new DateOnly(2026, 12, 21)), Today).ShouldBeEmpty();

    private static IReadOnlyList<NameSourceDto> Build(ContributionRecord[] rows, NameRecord[] names) =>
        NameRules.Build(rows, names, new TrendFilter(), Today);

    private static NameKindDto Kind(NameSourceDto source, string kind) => source.Kinds.Single(k => k.Kind == kind);

    private static NameRecord Skill(string contribution, string name, long count) => new(contribution, "skill", name, count);

    private static ContributionRecord Slice(
        string id, string session, string source = "claude", DateOnly? day = null, long? skills = null) => new()
        {
            ContributionId = id,
            Source = source,
            SessionId = session,
            Day = day ?? new DateOnly(2026, 12, 16),
            SkillInvocations = skills,
            ProjectHash = new string('a', 64),
            SaltId = "salt",
            ReadKind = ReadKind.Complete,
            SchemaVersion = 1,
        };
}
