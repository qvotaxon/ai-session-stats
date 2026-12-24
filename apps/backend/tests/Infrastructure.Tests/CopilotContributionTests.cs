using System;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using SessionInsights.Application.Snapshots;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Sessions;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.TestSupport;

namespace SessionInsights.Infrastructure.Tests;

/// <summary>The Copilot rows of the snapshot store, over made-up events. The real event format is not verified against a Copilot CLI.</summary>
public sealed class CopilotContributionTests
{
    private static readonly ContributionIdBuilder Ids = new();

    private const string Contract = "msdc-harness-version: msdc-harness@0.34.1";
    private const string OtherContract = "msdc-harness-version: msdc-harness@0.35.0";

    private static readonly ParseOptions s_all = new() { Contributions = true, Names = true };

    private readonly MockFileSystem _fs = new();

    private sealed class FixedZone(TimeZoneInfo zone) : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => zone;
    }

    private static string Day(int day, int hour, int minute) => $"2026-01-{day:00}T{hour:00}:{minute:00}:00.000Z";

    private static string SessionStart(string timestamp) => Json("session.start", timestamp, """{"copilotVersion":"1.0.117"}""");

    private static string User(string timestamp, string content = "hello") => Json("user.message", timestamp, $$"""{"content":"{{content}}"}""");

    private static string Turn(string timestamp) => Json("assistant.turn_start", timestamp, "{}");

    private static string Usage(string timestamp, string model, int input = 100, int output = 10, string cost = "1") =>
        Json("session.usage_record", timestamp, $$$"""{"usage":{"model":"{{{model}}}","inputTokens":{{{input}}},"outputTokens":{{{output}}},"cacheReadTokens":0,"cacheWriteTokens":0,"cost":{{{cost}}}}}""");

    private static string ToolEnd(string start, string end, string id, bool success = true, string? error = null)
    {
        var started = Json("tool.execution_start", start, $$$"""{"toolCallId":"{{{id}}}","toolName":"view","arguments":{"path":"C:\\secret\\tool-input.txt"}}""");
        var data = JsonSerializer.Serialize(new { toolCallId = id, success, error = error is null ? null : new { code = error } });
        return started + "\n" + Json("tool.execution_complete", end, data);
    }

    private static string Activation(string timestamp, string line = Contract) =>
        Json("hook.end", timestamp, JsonSerializer.Serialize(new { hookInvocationId = "h" + timestamp, hookType = "sessionStart", success = true, output = new { additionalContext = line } }));

    private static string HarnessSkill(string timestamp) =>
        Json("skill.invoked", timestamp, """{"name":"test","pluginName":"msdc-harness","pluginVersion":"0.34.1"}""");

    private (ParseResult Result, Session Session) Read(ParseOptions options, TimeZoneInfo? zone, params string[] lines)
    {
        var id = NewId();
        var path = Path.Combine(CopilotRoot, id, "events.jsonl");
        WriteLines(_fs, path, lines.SelectMany(l => l.Split('\n')));
        _fs.File.SetLastWriteTimeUtc(path, Now.AddHours(-1).UtcDateTime);
        var reader = new CopilotSessionReader(_fs, Options(), NullLogger<CopilotSessionReader>.Instance, new FixedZone(zone ?? TimeZoneInfo.Utc), new ContributionIdBuilder());
        var result = reader.ParseWithContributions(reader.Discover().Single(), Now, options).ShouldNotBeNull();
        return (result, result.Session);
    }

    private (ParseResult Result, Session Session) Read(params string[] lines) => Read(s_all, null, lines);

    private static ContributionRecord Slice(ParseResult result, string? model) =>
        result.Contributions.ShouldNotBeNull().Single(c => !c.IsSessionTotal && c.Model == model);

    private static ContributionRecord Total(ParseResult result, string kind) =>
        result.Contributions.ShouldNotBeNull().Single(c => c.SessionTotalKind == kind);

    [Fact]
    public void Copilot_CountersWithoutModel_OnModellessSlice()
    {
        var (result, session) = Read(
            SessionStart(Ts(0)), User(Ts(1)), Turn(Ts(2)), Json("assistant.turn_start", Ts(3), "{}", "sub1"),
            ToolEnd(Ts(4), Ts(5), "a"), ToolEnd(Ts(6), Ts(7), "b", success: false, error: "denied"),
            Json("hook.start", Ts(8), """{"hookInvocationId":"h1"}"""), Json("hook.end", Ts(9), """{"hookInvocationId":"h1","hookType":"preToolUse","success":false}"""),
            Json("skill.invoked", Ts(10), """{"name":"s1"}"""), Json("subagent.started", Ts(11), """{"agentName":"explore"}"""),
            Usage(Ts(12), "m1"));

        var modelless = Slice(result, null);
        modelless.ToolCalls.ShouldBe(2);
        modelless.ToolFailures.ShouldBe(1);
        modelless.Hooks.ShouldBe(1);
        modelless.HookFailures.ShouldBe(1);
        modelless.SkillInvocations.ShouldBe(1);
        modelless.SubagentInvocations.ShouldBe(1);
        session.ToolCallsSucceeded.ShouldBe(1);

        var modelSlice = Slice(result, "m1");
        modelSlice.InputTokens.ShouldBe(100);
        modelSlice.ToolCalls.ShouldBeNull();
        modelSlice.Hooks.ShouldBeNull();
    }

    [Fact]
    public void Contributions_SumEqualsSessionTotals()
    {
        var (result, session) = Read(
            SessionStart(Day(10, 10, 0)), User(Day(10, 10, 1)), Turn(Day(10, 10, 2)), Usage(Day(10, 10, 3), "m1", 100, 10), Usage(Day(10, 10, 4), "m2", 50, 5),
            User(Day(11, 9, 0)), Turn(Day(11, 9, 1)), Usage(Day(11, 9, 2), "m1", 200, 20), ToolEnd(Day(11, 9, 3), Day(11, 9, 4), "a"));

        var slices = result.Contributions.ShouldNotBeNull().Where(c => !c.IsSessionTotal).ToList();
        slices.Sum(s => s.InputTokens ?? 0).ShouldBe(session.Tokens.Input);
        slices.Sum(s => s.OutputTokens ?? 0).ShouldBe(session.Tokens.Output);
        slices.Sum(s => s.ToolCalls ?? 0).ShouldBe(session.ToolCallsSucceeded + session.ToolCallsFailed);
        slices.Select(s => s.Day).Distinct().Count().ShouldBe(2);
    }

    [Fact]
    public void Contributions_FieldNotAvailable_IsNullNotZero()
    {
        var (result, _) = Read(User(Ts(1)), Json("session.usage_record", Ts(2), """{"usage":{"model":"m1","inputTokens":5,"outputTokens":1}}"""));

        var modelless = Slice(result, null);
        modelless.InputTokens.ShouldBeNull();
        Slice(result, "m1").ToolCalls.ShouldBeNull();
    }

    [Fact]
    public void Contributions_NamesOff_NoNameInAnyRecord()
    {
        var (result, _) = Read(new ParseOptions { Contributions = true }, null,
            Json("skill.invoked", Ts(1), """{"name":"secret-skill","pluginName":"secret-plugin"}"""), Json("subagent.started", Ts(2), """{"agentName":"secret-agent"}"""));

        result.Names.ShouldBeNull();
        var json = JsonSerializer.Serialize(result.Contributions);
        json.ShouldNotContain("secret");
        Slice(result, null).SkillInvocations.ShouldBe(1);
    }

    [Fact]
    public void Contributions_NotRequested_StaysNull()
    {
        var (result, _) = Read(ParseOptions.Default, null, User(Ts(1)));

        result.Contributions.ShouldBeNull();
        result.Names.ShouldBeNull();
    }

    [Fact]
    public void Contributions_ReportTurnsExcluded()
    {
        var (result, _) = Read(
            User(Ts(0), "real prompt"), User(Ts(1), SessionInsights.Domain.Reports.ReportConstants.Prompt), Turn(Ts(2)), ToolEnd(Ts(3), Ts(4), "a"),
            Usage(Ts(5), "m1"), Json("skill.invoked", Ts(6), """{"name":"report-skill"}"""), User(Ts(7), "second prompt"));

        var modelless = Slice(result, null);
        modelless.ToolCalls.ShouldBe(0);
        modelless.SkillInvocations.ShouldBe(0);
        result.Contributions!.Any(c => c.Model == "m1").ShouldBeFalse();
        result.Names.ShouldNotBeNull().ShouldBeEmpty();
    }

    [Fact]
    public void Contributions_ReportPromptOnADayOfItsOwn_NoRowForThatDay()
    {
        var (result, _) = Read(
            User(Day(10, 10, 0), "real prompt"), User(Day(11, 9, 0), SessionInsights.Domain.Reports.ReportConstants.Prompt), User(Day(12, 9, 0), "next prompt"));

        result.Contributions.ShouldNotBeNull().Select(c => c.Day).ShouldBe([new DateOnly(2026, 1, 10), new DateOnly(2026, 1, 12)]);
    }

    [Fact]
    public void Contributions_AssistantTurnInsideAReportTurn_NoRow()
    {
        var (result, _) = Read(
            User(Day(10, 10, 0), "real prompt"), User(Day(10, 10, 1), SessionInsights.Domain.Reports.ReportConstants.Prompt), Turn(Day(11, 9, 0)));

        result.Contributions.ShouldNotBeNull().ShouldHaveSingleItem().Day.ShouldBe(new DateOnly(2026, 1, 10));
    }

    [Fact]
    public void Contributions_DayWithOnlyAnAssistantTurn_OneRow()
    {
        var (result, _) = Read(User(Day(10, 10, 0)), Turn(Day(11, 9, 0)));

        var row = result.Contributions.ShouldNotBeNull().Where(c => c.Day == new DateOnly(2026, 1, 11)).ShouldHaveSingleItem();
        row.Model.ShouldBeNull();
    }

    [Fact]
    public void Day_2330LocalDec31_IsDec31Month12()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("plus1", TimeSpan.FromHours(1), "plus1", "plus1");

        var (result, _) = Read(s_all, zone, User("2025-12-31T22:30:00.000Z"));

        Slice(result, null).Day.ShouldBe(new DateOnly(2025, 12, 31));
    }

    [Fact]
    public void Day_0030LocalJan1_Is2330UtcDec31_IsJan1Month01()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("plus1", TimeSpan.FromHours(1), "plus1", "plus1");

        var (result, _) = Read(s_all, zone, User("2025-12-31T23:30:00.000Z"));

        Slice(result, null).Day.ShouldBe(new DateOnly(2026, 1, 1));
    }

    [Fact]
    public void Day_EventWithoutTime_UsesTheDayOfTheSessionStart()
    {
        var (result, _) = Read(SessionStart(Day(10, 10, 0)), """{"type":"user.message","data":{"content":"no time"}}""");

        Slice(result, null).Day.ShouldBe(new DateOnly(2026, 1, 10));
    }

    [Fact]
    public void Harness_TwoActivationsInSlice_Used()
    {
        var (result, _) = Read(
            SessionStart(Day(10, 10, 0)), Activation(Day(10, 10, 1)), User(Day(10, 10, 2)),
            Activation(Day(10, 10, 5), OtherContract), User(Day(10, 10, 6)));

        var modelless = Slice(result, null);
        modelless.HarnessUsed.ShouldBeTrue();
    }

    [Fact]
    public void Harness_UnattributedEventInSlice_StillUsed()
    {
        var (result, _) = Read(
            SessionStart(Day(10, 10, 0)), Activation(Day(10, 10, 1)),
            HarnessSkill(Day(11, 9, 0)), Json("tool.execution_start", Day(11, 9, 1), """{"toolCallId":"c","toolName":"view","parentToolCallId":"t"}"""),
            Json("tool.execution_complete", Day(11, 9, 2), """{"toolCallId":"c","success":true}"""));

        var modelless = result.Contributions!.Single(c => c.Day == new DateOnly(2026, 1, 11));
        modelless.HarnessUsed.ShouldBeTrue();
    }

    [Fact]
    public void Harness_HarnessSkillOnTheSlice_Used()
    {
        var (result, _) = Read(
            SessionStart(Day(10, 10, 0)), Activation(Day(10, 10, 1)),
            HarnessSkill(Day(11, 9, 0)), ToolEnd(Day(11, 9, 1), Day(11, 9, 2), "a"));

        var modelless = result.Contributions!.Single(c => c.Day == new DateOnly(2026, 1, 11));
        modelless.HarnessUsed.ShouldBeTrue();
    }

    [Fact]
    public void Harness_NoHarnessEvidence_NotUsed()
    {
        var (result, _) = Read(User(Ts(1)));

        Slice(result, null).HarnessUsed.ShouldBeFalse();
    }

    [Fact]
    public void Contributions_NoPromptToolInputOrPathInAnyField()
    {
        var (result, _) = Read(
            SessionStart(Ts(0)), User(Ts(1), "SECRET-PROMPT"), ToolEnd(Ts(2), Ts(3), "a"), Usage(Ts(4), "m1"),
            Json("skill.invoked", Ts(5), """{"name":"my-skill"}"""), Json("session.shutdown", Ts(6), """{"totalPremiumRequests":1,"totalNanoAiu":2,"modelMetrics":{"m1":{"requests":{"count":1},"usage":{"inputTokens":1}}}}"""));

        var json = JsonSerializer.Serialize(result.Contributions) + JsonSerializer.Serialize(result.Names);
        json.ShouldNotContain("SECRET-PROMPT");
        json.ShouldNotContain("tool-input");
        json.ShouldNotContain("secret");
        json.ShouldNotContain("events.jsonl");
        json.ShouldNotContain(CopilotRoot.Replace("\\", "\\\\"));
        json.ShouldNotContain("view");
    }

    [Fact]
    public void Copilot_SessionTotal_NotSummedWithUsageRecords()
    {
        var (result, _) = Read(
            Usage(Ts(1), "m1", 100, 10), Usage(Ts(2), "m1", 100, 10),
            Json("session.shutdown", Ts(3), """{"totalPremiumRequests":3,"totalNanoAiu":42,"modelMetrics":{"m1":{"requests":{"count":2},"usage":{"inputTokens":200,"outputTokens":20}}}}"""));

        Slice(result, "m1").InputTokens.ShouldBe(200);
        var perModel = Total(result, SessionTotalKinds.Model("m1"));
        perModel.IsSessionTotal.ShouldBeTrue();
        perModel.Model.ShouldBe("m1");
        perModel.InputTokens.ShouldBeNull();
    }

    [Fact]
    public void Copilot_ModelTotal_ModelEqualsItsModel()
    {
        var (result, _) = Read(
            Json("session.shutdown", Ts(3), """{"totalPremiumRequests":3,"totalNanoAiu":42,"modelMetrics":{"m1":{"requests":{"count":2},"usage":{"inputTokens":200}}}}"""));

        foreach (var total in result.Contributions!.Where(c => c.IsSessionTotal))
        {
            total.SessionTotalKind.ShouldBe(SessionTotalKinds.Model(total.Model.ShouldNotBeNull()));
        }
    }

    [Fact]
    public void NotBefore_CopilotEventsBeforeWatermark_Excluded()
    {
        var options = new ParseOptions { Contributions = true, Names = true, NotBefore = DateTimeOffset.Parse(Ts(3), System.Globalization.CultureInfo.InvariantCulture) };
        var (result, session) = Read(
            options, null,
            SessionStart(Ts(0)), User(Ts(1)), Json("skill.invoked", Ts(2), """{"name":"early-skill"}"""),
            User(Ts(3)), User(Ts(5)), Json("skill.invoked", Ts(6), """{"name":"late-skill"}"""), """{"type":"user.message","data":{"content":"no time"}}""",
            Json("session.shutdown", Ts(7), """{"totalPremiumRequests":1,"totalNanoAiu":2,"modelMetrics":{"m1":{"requests":{"count":1},"usage":{"inputTokens":1}}}}"""));

        var modelless = result.Contributions!.Single(c => !c.IsSessionTotal);
        modelless.SkillInvocations.ShouldBe(1);
        result.Names!.Select(n => n.Name).ShouldBe(["late-skill"]);
        // The session started before the watermark: its cumulative totals are not written (ADR-0008, amendment of #544).
        result.Contributions!.ShouldNotContain(c => c.IsSessionTotal);
        session.UserTurns.ShouldBe(4);
    }

    [Fact]
    public void Copilot_SessionTotal_PerModel_DistinctIds()
    {
        var (result, session) = Read(
            Json("session.shutdown", Ts(3), """{"totalPremiumRequests":3,"totalNanoAiu":42,"modelMetrics":{"m1":{"requests":{"count":2},"usage":{"inputTokens":200}},"m2":{"requests":{"count":1},"usage":{"inputTokens":50}}}}"""));

        var totals = result.Contributions!.Where(c => c.IsSessionTotal).ToList();
        totals.Count.ShouldBe(2);
        totals.Select(t => t.ContributionId).Distinct().Count().ShouldBe(2);
        foreach (var total in totals)
        {
            total.ContributionId.ShouldBe(Ids.ForSessionTotal("copilot", session.Id, total.SessionTotalKind!));
        }
    }

    [Fact]
    public void Copilot_Shutdown_WritesNoCostRowAndNoFigureOnAModelRow()
    {
        var (result, _) = Read(
            SessionStart(Day(10, 10, 0)), User(Day(10, 10, 1)),
            Json("session.shutdown", Day(10, 10, 2), """{"totalPremiumRequests":3,"totalNanoAiu":42,"modelMetrics":{"m1":{"requests":{"count":2},"usage":{"inputTokens":200,"outputTokens":20}}}}"""));

        var total = result.Contributions!.Single(c => c.IsSessionTotal);
        (total.SessionTotalKind, total.Model, total.Day).ShouldBe((SessionTotalKinds.Model("m1"), "m1", new DateOnly(2026, 1, 10)));
        (total.InputTokens, total.OutputTokens, total.CacheReadTokens, total.CacheWriteTokens, total.ReasoningTokens).ShouldBe((null, null, null, null, null));
        JsonSerializer.Serialize(result.Contributions).ShouldNotContain("Cost");
        JsonSerializer.Serialize(result.Contributions).ShouldNotContain("Requests");
    }

    [Theory]
    [InlineData("""{"totalPremiumRequests":3}""")]
    [InlineData("""{"totalNanoAiu":42}""")]
    public void Copilot_ReportedUseAndNoRowOnTheStartDay_OneRowWithoutFigures(string shutdown)
    {
        // The session starts on the 10th and everything it counts is on the 11th: without this row it would leave the 10th.
        var (result, session) = Read(SessionStart(Day(10, 23, 0)), User(Day(11, 1, 0)), Json("session.shutdown", Day(11, 1, 1), shutdown));

        var row = result.Contributions!.Single(c => c.Day == new DateOnly(2026, 1, 10));
        row.ContributionId.ShouldBe(Ids.ForSlice("copilot", session.Id, ContributionId.MainFileKey, row.Day, null));
        (row.IsSessionTotal, row.Model, row.HarnessUsed).ShouldBe((false, null, false));
        (row.InputTokens, row.OutputTokens, row.CacheReadTokens, row.CacheWriteTokens, row.ReasoningTokens).ShouldBe((null, null, null, null, null));
        (row.ToolCalls, row.ToolFailures, row.SkillInvocations, row.SubagentInvocations, row.Hooks, row.HookFailures).ShouldBe((null, null, null, null, null, null));
        result.Contributions!.Count.ShouldBe(2);
    }

    [Theory]
    [InlineData("""{"totalPremiumRequests":3}""", 1)]
    [InlineData("""{"totalPremiumRequests":3,"modelMetrics":{"m1":{"requests":{"count":1},"usage":{"inputTokens":1}}}}""", 2)]
    public void Copilot_ReportedUseWithARowOnTheStartDay_NoExtraRow(string shutdown, int rows)
    {
        var (result, _) = Read(SessionStart(Day(10, 10, 0)), User(Day(10, 10, 1)), Json("session.shutdown", Day(10, 10, 2), shutdown));

        result.Contributions!.Count.ShouldBe(rows);
    }

    [Fact]
    public void Copilot_ReportedUseOfASessionStartedBeforeTheClear_NoRow()
    {
        var options = new ParseOptions { Contributions = true, NotBefore = DateTimeOffset.Parse(Day(11, 0, 0), System.Globalization.CultureInfo.InvariantCulture) };

        var (result, _) = Read(options, null, SessionStart(Day(10, 10, 0)), Json("session.shutdown", Day(12, 8, 0), """{"totalPremiumRequests":3}"""));

        result.Contributions.ShouldNotBeNull().ShouldBeEmpty();
    }

    [Fact]
    public void Copilot_NoShutdown_NoSessionTotalRow()
    {
        var (result, _) = Read(User(Ts(1)), Usage(Ts(2), "m1"));

        result.Contributions!.Any(c => c.IsSessionTotal).ShouldBeFalse();
    }

    [Fact]
    public void Copilot_RepeatedShutdowns_OneRowForEachModel()
    {
        var (result, _) = Read(
            Json("session.shutdown", Ts(3), """{"totalPremiumRequests":3,"modelMetrics":{"m1":{"requests":{"count":2},"usage":{"inputTokens":200}}}}"""),
            Json("session.shutdown", Ts(9), """{"totalPremiumRequests":5,"modelMetrics":{"m1":{"requests":{"count":4},"usage":{"inputTokens":350}}}}"""));

        result.Contributions!.Where(c => c.IsSessionTotal).Select(c => c.SessionTotalKind).ShouldBe([SessionTotalKinds.Model("m1")]);
    }

    [Fact]
    public void Copilot_SessionTotal_TakesTheDayOfTheSessionStart()
    {
        var (result, _) = Read(SessionStart(Day(10, 10, 0)), Json("session.shutdown", Day(12, 8, 0), """{"modelMetrics":{"m1":{"requests":{"count":1},"usage":{"inputTokens":1}}}}"""));

        Total(result, SessionTotalKinds.Model("m1")).Day.ShouldBe(new DateOnly(2026, 1, 10));
    }

    [Fact]
    public void Copilot_SubagentStarted_NameKindSubagent()
    {
        var (result, _) = Read(Json("subagent.started", Ts(1), """{"agentName":"explore"}"""));

        var names = result.Names.ShouldNotBeNull();
        var name = names.Single();
        (name.Kind, name.Name, name.Count).ShouldBe((NameKinds.Subagent, "explore", 1L));
        name.ContributionId.ShouldBe(Slice(result, null).ContributionId);
    }

    [Fact]
    public void Copilot_Names_PerSliceCountsSumToInvocations()
    {
        var (result, _) = Read(
            Json("skill.invoked", Day(10, 10, 1), """{"name":"a"}"""), Json("skill.invoked_ref", Day(10, 10, 2), """{"name":"a"}"""), Json("skill.invoked", Day(10, 10, 3), "{}"),
            Json("subagent.started", Day(10, 10, 4), """{"agentName":"x"}"""), Json("subagent.started", Day(10, 10, 5), "{}"),
            Json("skill.invoked", Day(11, 10, 1), """{"name":"b"}"""));

        foreach (var slice in result.Contributions!)
        {
            var names = result.Names!.Where(n => n.ContributionId == slice.ContributionId).ToList();
            names.Where(n => n.Kind == NameKinds.Skill).Sum(n => n.Count).ShouldBe(slice.SkillInvocations ?? 0);
            names.Where(n => n.Kind == NameKinds.Subagent).Sum(n => n.Count).ShouldBe(slice.SubagentInvocations ?? 0);
        }

        result.Names!.Single(n => n.Kind == NameKinds.Skill && n.Name == "unknown").Count.ShouldBe(1);
        result.Names!.Single(n => n.Kind == NameKinds.Subagent && n.Name == "unknown").Count.ShouldBe(1);
        result.Names!.Any(n => n.Kind == NameKinds.Agent).ShouldBeFalse();
    }

    [Fact]
    public void Copilot_SkillInvoked_PluginNameKindPlugin()
    {
        var (result, _) = Read(
            Json("skill.invoked", Ts(1), """{"name":"s1","pluginName":"p1"}"""), Json("skill.invoked", Ts(2), """{"name":"s1"}"""));

        var names = result.Names!;
        names.Single(n => n.Kind == NameKinds.Plugin).ShouldBe(new NameRecord(Slice(result, null).ContributionId, NameKinds.Plugin, "p1", 1));
        names.Single(n => n.Kind == NameKinds.Skill && n.Name == "s1").Count.ShouldBe(2);
    }

    [Fact]
    public void Copilot_EventWithoutId_CountedInItsSlice()
    {
        var (result, _) = Read(
            """{"type":"tool.execution_complete","id":"e1","timestamp":"2026-01-10T10:01:00.000Z","data":{"toolCallId":"a","success":true}}""",
            """{"type":"tool.execution_complete","timestamp":"2026-01-10T10:02:00.000Z","data":{"toolCallId":"b","success":true}}""");

        Slice(result, null).ToolCalls.ShouldBe(2);
    }

    [Fact]
    public void Contributions_SliceIdsUseTheMainFileKey()
    {
        var (result, session) = Read(User(Ts(1)));

        var slice = Slice(result, null);
        slice.ContributionId.ShouldBe(Ids.ForSlice("copilot", session.Id, ContributionId.MainFileKey, new DateOnly(2026, 1, 10), null));
        (slice.Source, slice.SessionId).ShouldBe(("copilot", session.Id));
    }

    [Fact]
    public void Copilot_SliceRows_FileKeyMain()
    {
        var (result, _) = Read(User(Ts(1)), Usage(Ts(2), "gpt-5"));

        result.Contributions.ShouldNotBeNull().Where(c => !c.IsSessionTotal).ShouldNotBeEmpty();
        result.Contributions!.Where(c => !c.IsSessionTotal).ShouldAllBe(c => c.FileKey == ContributionId.MainFileKey);
        result.Contributions!.Where(c => c.IsSessionTotal).ShouldAllBe(c => c.FileKey == null);
    }

    [Fact]
    public void Copilot_FilesRead_EventsJsonlOnly()
    {
        var (result, _) = Read(User(Ts(1)));

        // events.jsonl is the main file; workspace.yaml counts nothing and is not listed.
        result.FilesRead.ShouldBe([new FileRead(ContributionId.MainFileKey, ReadKind.Complete)]);
    }

    [Fact]
    public void Copilot_FilesRead_CarriesTheReadKindOfTheSession()
    {
        var (result, _) = Read(User(Ts(1)), """{"type":"user.message","timestamp":"2026-01-10T10:02:00.000Z","data":{"con""");

        result.FilesRead.ShouldBe([new FileRead(ContributionId.MainFileKey, ReadKind.Incomplete)]);
    }

    [Fact]
    public void ReadKind_TornLastLine_Incomplete()
    {
        var (result, _) = Read(User(Ts(1)), """{"type":"user.message","timestamp":"2026-01-10T10:02:00.000Z","data":{"con""");

        result.Contributions!.ShouldAllBe(c => c.ReadKind == ReadKind.Incomplete);
    }

    [Fact]
    public void ReadKind_CompleteFileNotRecentlyWritten_Complete()
    {
        var (result, _) = Read(User(Ts(1)));

        result.Contributions!.ShouldAllBe(c => c.ReadKind == ReadKind.Complete);
    }

    [Fact]
    public void ReadKind_FileWrittenInTheActiveWindow_Incomplete()
    {
        var id = NewId();
        var path = Path.Combine(CopilotRoot, id, "events.jsonl");
        WriteLines(_fs, path, [User(Ts(1))]);
        _fs.File.SetLastWriteTimeUtc(path, Now.AddMinutes(-1).UtcDateTime);
        var reader = new CopilotSessionReader(_fs, Options(), NullLogger<CopilotSessionReader>.Instance, new FixedZone(TimeZoneInfo.Utc), new SessionInsights.Application.Snapshots.ContributionIdBuilder());

        var result = reader.ParseWithContributions(reader.Discover().Single(), Now, s_all).ShouldNotBeNull();

        result.Contributions!.ShouldAllBe(c => c.ReadKind == ReadKind.Incomplete);
    }

    [Theory]
    [InlineData("""{"usage":{"inputTokens":5,"outputTokens":1,"cost":2}}""")]
    [InlineData("""{"usage":{"model":"","inputTokens":5,"outputTokens":1,"cost":2}}""")]
    public void Copilot_UsageRecordWithoutModel_OnModellessSlice(string data)
    {
        var (result, session) = Read(Json("session.usage_record", Ts(1), data));

        // ADR-0008, "The modelless slice": no count is attributed to a model that its event does not name.
        result.Contributions!.Any(c => c.Model is not null).ShouldBeFalse();
        var modelless = Slice(result, null);
        modelless.InputTokens.ShouldBe(5);
        modelless.OutputTokens.ShouldBe(1);
        modelless.ToolCalls.ShouldBe(0);
        session.TokensByModel.Count.ShouldBe(1);
        session.Tokens.Input.ShouldBe(5);
    }

    [Fact]
    public void Copilot_InvocationWithEmptyOrMissingName_CountedUnderUnknown()
    {
        var (result, _) = Read(
            Json("skill.invoked", Ts(1), """{"name":""}"""), Json("skill.invoked", Ts(2), "{}"),
            Json("subagent.started", Ts(3), """{"agentName":""}"""), Json("subagent.started", Ts(4), "{}"));

        var names = result.Names!;
        names.Single(n => n.Kind == NameKinds.Skill).ShouldBe(new NameRecord(Slice(result, null).ContributionId, NameKinds.Skill, "unknown", 2));
        names.Single(n => n.Kind == NameKinds.Subagent).ShouldBe(new NameRecord(Slice(result, null).ContributionId, NameKinds.Subagent, "unknown", 2));
        names.Any(n => n.Name.Length == 0).ShouldBeFalse();
    }

    private static DateTimeOffset At(int minute) => new(2026, 1, 10, 10, minute, 0, TimeSpan.Zero);

    private static HarnessEvidence.Windows TwoWindows() => new(
    [
        new HarnessObservation(At(1), "activation", "0.34.1", "contract", null),
        new HarnessObservation(At(10), "activation", "0.35.0", "contract", null),
    ]);

    [Fact]
    public void Windows_EventAfterActivation_BelongsToItsWindow()
    {
        TwoWindows().Of(At(5), At(5), true).Version.ShouldBe("0.34.1");
        TwoWindows().Of(At(12), At(12), true).Version.ShouldBe("0.35.0");
    }

    [Fact]
    public void Windows_EventWithTheTimestampOfAnActivation_IsUnattributed()
    {
        // The event is at the second activation's instant and started inside the first window: still not attributable.
        TwoWindows().Of(At(10), At(9), true).Version.ShouldBeNull();
        TwoWindows().Of(At(1), At(1), true).Version.ShouldBeNull();
    }

    [Fact]
    public void Windows_EventThatStartedAtTheActivation_IsUnattributed()
    {
        // The start must be strictly after the activation.
        TwoWindows().Of(At(5), At(1), true).Version.ShouldBeNull();
        TwoWindows().Of(At(5), At(2), true).Version.ShouldBe("0.34.1");
    }

    [Fact]
    public void Windows_IneligibleEventOrEventBeforeEveryWindow_IsUnattributed()
    {
        TwoWindows().Of(At(5), At(5), false).Version.ShouldBeNull();
        TwoWindows().Of(At(0), At(0), true).Version.ShouldBeNull();
        TwoWindows().Of(null, null, true).Version.ShouldBeNull();
    }
}
