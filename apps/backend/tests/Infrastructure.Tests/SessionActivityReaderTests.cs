using System;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using SessionInsights.Domain.Reports;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Sessions;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.ClaudeTranscriptRows;
using static SessionInsights.Infrastructure.Tests.TestSupport;

namespace SessionInsights.Infrastructure.Tests;

/// <summary>What the readers feed into where a session's time went (#256). Every row here is invented.</summary>
public sealed class SessionActivityReaderTests
{
    private const string Marker = "zz-marker-zz";
    private readonly MockFileSystem fs = new();

    private static long Ms(int minutes) => minutes * 60_000L;

    private Session ParseClaude(string[] main, params (string Agent, string[] Lines)[] subagents)
    {
        var id = NewId();
        WriteLines(fs, $@"{ClaudeRoot}\proj\{id}.jsonl", main);
        foreach (var (agent, lines) in subagents)
        {
            WriteLines(fs, $@"{ClaudeRoot}\proj\{id}\subagents\agent-{agent}.jsonl", lines);
        }

        var reader = new ClaudeSessionReader(fs, Options(), NullLogger<ClaudeSessionReader>.Instance, TimeProvider.System, new Application.Snapshots.ContributionIdBuilder());
        return reader.Parse(reader.Discover().Single(g => g.SessionId == id), Now)!;
    }

    private Session ParseCopilot(params string[] lines)
    {
        var id = NewId();
        WriteLines(fs, $@"{CopilotRoot}\{id}\events.jsonl", lines);
        var reader = new CopilotSessionReader(fs, Options(), NullLogger<CopilotSessionReader>.Instance, TimeProvider.System, new Application.Snapshots.ContributionIdBuilder());
        return reader.Parse(reader.Discover().Single(g => g.SessionId == id), Now)!;
    }

    private static string Assistant(int minute, string id, string stop, string tools = "") =>
        $$$"""{"type":"assistant","timestamp":"{{{Ts(minute)}}}","message":{"id":"{{{id}}}","model":"claude-x","stop_reason":"{{{stop}}}","usage":{"input_tokens":1,"output_tokens":1},"content":[{{{tools}}}]}}""";

    private static string Result(int minute, string call, string agent) =>
        $$$"""{"type":"user","timestamp":"{{{Ts(minute)}}}","toolUseResult":{"agentId":"{{{agent}}}"},"message":{"content":[{"type":"tool_result","tool_use_id":"{{{call}}}"}]}}""";

    [Fact]
    public void Parse_Claude_TwoSubagentsAtOnce_GivesTimesPerSubagentAndOneSetOfWindows()
    {
        var session = ParseClaude(
            [
                Usr(Ts(0)),
                Assistant(1, "m1", "tool_use", Tools(AgentUse("c1", "explore"), Use("c2", "Agent"))),
                Result(4, "c1", "one"),
                Result(5, "c2", "two"),
                Assistant(6, "m2", "end_turn"),
            ],
            ("one", [Usr(Ts(1)), Assistant(3, "s1", "end_turn")]),
            ("two", [Usr(Ts(1)), Assistant(5, "s2", "end_turn")]),
            ("zzz", [Usr(Ts(2))]));

        session.Timing.Main.ShouldBe(new AgentTime(Ms(2), null, Ms(4), 0, 0));
        session.Timing.Subagents.Select(s => (s.Type, s.Time.WorkingMs)).ShouldBe([("explore", Ms(2)), (null, Ms(4)), (null, 0L)]);
        session.Timing.Windows.ShouldBe([new ActivityWindow(DateTimeOffset.Parse(Ts(0)), DateTimeOffset.Parse(Ts(6)))]);
        session.Timing.Live.ShouldSatisfyAllConditions(l => l.MainWorking.ShouldBeFalse(), l => l.SubagentCallOpen.ShouldBeFalse());
    }

    [Fact]
    public void Parse_Claude_ReportTurnsSummariesAndHooks_AddNoTimeAndNoWindow()
    {
        var session = ParseClaude(
        [
            Usr(Ts(0)),
            Assistant(1, "m1", "end_turn"),
            Usr(Ts(2), ReportConstants.Prompt),
            Assistant(20, "m2", "end_turn"),
            $$"""{"type":"system","subtype":"away_summary","timestamp":"{{Ts(30)}}","content":"{{Marker}}"}""",
            Hook(Ts(40)),
        ]);

        session.Timing.Main.ShouldBe(new AgentTime(Ms(1), null, 0, 0, 0));
        session.Timing.Windows.ShouldBe([new ActivityWindow(DateTimeOffset.Parse(Ts(0)), DateTimeOffset.Parse(Ts(1)))]);
    }

    [Fact]
    public void Parse_Copilot_TwoSubagents_GivesTheirTypeWhereASubagentStartedNamesTheCall()
    {
        var session = ParseCopilot(
            Json("user.message", Ts(0), $$"""{"content":"{{Marker}}"}"""),
            Json("tool.execution_start", Ts(1), """{"toolCallId":"c1","toolName":"task"}"""),
            Json("tool.execution_start", Ts(1), """{"toolCallId":"c2","toolName":"task"}"""),
            Json("subagent.started", Ts(1), """{"toolCallId":"c1","agentName":"explore"}""", "c1"),
            Json("assistant.message", Ts(3), "{}", "c1"),
            Json("assistant.message", Ts(4), "{}", "c2"),
            Json("tool.execution_complete", Ts(4), """{"toolCallId":"c1"}"""),
            Json("tool.execution_complete", Ts(4), """{"toolCallId":"c2"}"""),
            Json("assistant.message", Ts(5), "{}"),
            Json("assistant.turn_end", Ts(5), "{}"));

        session.Timing.Main.ShouldBe(new AgentTime(Ms(2), null, Ms(3), 0, 0));
        session.Timing.Subagents.Select(s => s.Type).ShouldBe(["explore", null]);
        session.Timing.Windows.Count.ShouldBe(1);
        session.Timing.Live.MainWorking.ShouldBeFalse();
        JsonSerializer.Serialize(session.Timing).ShouldNotContain(Marker);
    }

    [Fact]
    public void Parse_Copilot_AnAbortDuringASubagentsCall_LeavesNoCallOpen()
    {
        var session = ParseCopilot(
            Json("user.message", Ts(0), """{"content":"hello"}"""),
            Json("tool.execution_start", Ts(1), """{"toolCallId":"c1","toolName":"task"}"""),
            Json("tool.execution_start", Ts(1), """{"toolCallId":"t","toolName":"bash"}""", "c1"),
            Json("abort", Ts(2), """{"reason":"user_initiated"}"""));

        session.Timing.Live.ShouldSatisfyAllConditions(l => l.MainWorking.ShouldBeFalse(), l => l.SubagentCallOpen.ShouldBeFalse());
    }

    [Theory]
    [InlineData("assistant.message")]
    [InlineData("subagent.completed")]
    public void Parse_Copilot_AMalformedLineReadForActivityOnly_IsNotASkippedLine(string type)
    {
        var session = ParseCopilot(
            Json("user.message", Ts(0), """{"content":"hello"}"""),
            "{\"type\":\"" + type + "\",\"data\":{");

        session.HasSkippedLines.ShouldBeFalse();
    }

    [Fact]
    public void Parse_Claude_TheRowsOfOneAnswer_KeepTheTurnOpenBetweenThem()
    {
        var session = ParseClaude([Usr(Ts(0)), Assistant(1, "m1", "end_turn"), Assistant(3, "m1", "end_turn")]);

        session.Timing.Main.ShouldBe(new AgentTime(Ms(3), null, 0, 0, 0));
        session.Timing.Live.MainWorking.ShouldBeFalse();
    }

    [Fact]
    public void Parse_Copilot_AnOpenQuestionThenShutdown_IsSignalled()
    {
        var session = ParseCopilot(
            Json("user.message", Ts(0), """{"content":"hello"}"""),
            Json("tool.execution_start", Ts(1), "{\"toolCallId\":\"q\",\"toolName\":\"ask_user\",\"arguments\":{\"question\":\"" + Marker + "\"}}"),
            Json("session.shutdown", Ts(2), "{}"));

        session.Timing.Live.ShouldSatisfyAllConditions(l => l.QuestionOpen.ShouldBeTrue(), l => l.ShutDown.ShouldBeTrue());
    }
}
