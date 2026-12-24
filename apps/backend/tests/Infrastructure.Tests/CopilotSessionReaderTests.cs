using System;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using SessionInsights.Domain.Reports;
using SessionInsights.Infrastructure.Sessions;
using Xunit;
using PermissionDenialSplit = SessionInsights.Domain.Sessions.PermissionDenialSplit;
using static SessionInsights.Infrastructure.Tests.TestSupport;

namespace SessionInsights.Infrastructure.Tests;

public sealed class CopilotSessionReaderTests
{
    private readonly MockFileSystem fs = new();

    private CopilotSessionReader Reader() => new(fs, Options(), NullLogger<CopilotSessionReader>.Instance, TimeProvider.System, new SessionInsights.Application.Snapshots.ContributionIdBuilder());

    private CopilotSessionReader Reader(ListLogger<CopilotSessionReader> logger) => new(fs, Options(), logger, TimeProvider.System, new SessionInsights.Application.Snapshots.ContributionIdBuilder());

    private SessionFileGroup Write(string id, params string[] lines)
    {
        WriteLines(fs, $@"{CopilotRoot}\{id}\events.jsonl", lines);
        fs.AddFile($@"{CopilotRoot}\{id}\workspace.yaml", new MockFileData("id: x\ncwd: C:\\work\\demo\nname: Demo session\ncreated_at: 2026-01-10T10:00:00Z\n"));
        return Reader().Discover().Single(g => g.SessionId == id);
    }

    [Fact]
    public void Parse_records_workflow_signals_from_user_messages_only()
    {
        var path = Path.Combine(Path.GetTempPath(), "copilot", "events.jsonl");
        WriteLines(fs, path, [
            Json("user.message", Ts(0), """{"content":"Please run the unit tests"}"""),
            Json("assistant.message", Ts(1), """{"content":"Run the unit tests"}"""),
            Json("user.message", Ts(2), $$"""{"content":"{{ReportConstants.Prompt}}"}"""),
            Json("user.message", Ts(3), """{"content":"Could you rerun the integration tests?"}""")]);

        var session = Reader().Parse(new SessionFileGroup(NewId(), "", [path]), Now)!;
        var prompts = session.SkillPrompts;
        prompts.Select(p => p.Text).ShouldBe(["Please run the unit tests", "Could you rerun the integration tests?"]);
        prompts.Select(p => p.At).ShouldBe([(DateTimeOffset?)DateTimeOffset.Parse(Ts(0)), DateTimeOffset.Parse(Ts(3))]);
    }

    [Fact]
    public void Parse_uses_the_overview_of_the_latest_compaction_as_recap()
    {
        var id = NewId();
        var group = Write(
            id,
            Json("session.start", Ts(0), "{}"),
            Json("user.message", Ts(1), """{"content":"hello"}"""),
            Json("session.compaction_complete", Ts(2), """{"summaryContent":"<overview>first</overview>"}"""),
            Json("session.compaction_complete", Ts(5), """{"summaryContent":"<history>x</history><overview>\n second \n</overview>"}"""));

        var session = Reader().Parse(group, Now)!;

        session.Recap.ShouldBe("second");
        session.RecapAt.ShouldBe(DateTimeOffset.Parse(Ts(5)));
    }

    [Fact]
    public void Parse_ignores_compactions_without_an_overview_section()
    {
        var id = NewId();
        var group = Write(
            id,
            Json("session.start", Ts(0), "{}"),
            Json("user.message", Ts(1), """{"content":"hello"}"""),
            Json("session.compaction_complete", Ts(2), """{"summaryContent":"<overview>kept</overview>"}"""),
            Json("session.compaction_complete", Ts(3), """{"summaryContent":"<history>no overview</history>"}"""),
            Json("session.compaction_complete", Ts(4), """{"summaryContent":"<overview>   </overview>"}"""),
            Json("session.compaction_complete", Ts(5), "{}"));

        var session = Reader().Parse(group, Now)!;

        session.Recap.ShouldBe("kept");
        session.RecapAt.ShouldBe(DateTimeOffset.Parse(Ts(2)));
    }

    [Fact]
    public void Parse_has_no_recap_when_no_compaction_happened()
    {
        var group = Write(NewId(), Json("session.start", Ts(0), "{}"), Json("user.message", Ts(1), """{"content":"hello"}"""));

        var session = Reader().Parse(group, Now)!;

        session.Recap.ShouldBeNull();
        session.RecapAt.ShouldBeNull();
    }

    [Fact]
    public void Parse_truncates_an_overlong_recap()
    {
        var overview = new string('x', 5000);
        var group = Write(
            NewId(),
            Json("session.start", Ts(0), "{}"),
            Json("user.message", Ts(1), """{"content":"hello"}"""),
            Json("session.compaction_complete", Ts(2), $$"""{"summaryContent":"<overview>{{overview}}</overview>"}"""));

        Reader().Parse(group, Now)!.Recap!.Length.ShouldBe(SessionInsights.Domain.Sessions.Session.MaxRecapLength);
    }

    [Fact]
    public void Parse_with_shutdown_uses_model_metrics_and_normalises_cache_tokens()
    {
        var id = NewId();
        var group = Write(
            id,
            Json("session.start", Ts(0), "{}"),
            Json("user.message", Ts(1), """{"content":"hello"}"""),
            Json("assistant.turn_start", Ts(1, 5), "{}"),
            Json("tool.execution_start", Ts(2), """{"toolCallId":"a","toolName":"view"}"""),
            Json("tool.execution_complete", Ts(2, 1), """{"toolCallId":"a","success":true}"""),
            Json("tool.execution_start", Ts(3), """{"toolCallId":"b","toolName":"powershell"}"""),
            Json("tool.execution_complete", Ts(3, 2), """{"toolCallId":"b","success":false,"error":{"code":"denied"}}"""),
            Json("hook.start", Ts(4), """{"hookInvocationId":"h1","hookType":"preToolUse"}"""),
            Json("hook.end", Ts(4, 1), """{"hookInvocationId":"h1","hookType":"preToolUse","success":true}"""),
            Json("subagent.started", Ts(5), """{"agentName":"explore"}"""),
            Json("session.shutdown", Ts(9), """{"totalPremiumRequests":2,"totalApiDurationMs":1500,"modelMetrics":{"m1":{"requests":{"count":3,"cost":2},"usage":{"inputTokens":1000,"outputTokens":50,"cacheReadTokens":600,"cacheWriteTokens":100,"reasoningTokens":10}}},"codeChanges":{"linesAdded":7,"linesRemoved":2,"filesModified":["a","b"]}}"""));

        var session = Reader().Parse(group, Now)!;

        session.Source.ToString().ShouldBe("Copilot");
        session.Title.ShouldBe("Demo session");
        session.Project.ShouldBe("demo");
        session.Tokens.Input.ShouldBe(300);
        session.Tokens.CacheRead.ShouldBe(600);
        session.Tokens.Total.ShouldBe(1050);
        session.ToolCallsSucceeded.ShouldBe(1);
        session.ToolCallsFailed.ShouldBe(1);
        session.GuardTotal.ShouldBe(1, "the denied tool call is a permission denial");
        session.HookTotal.ShouldBe(1);
        session.SubagentTotal.ShouldBe(1);
        session.CodeChanges!.FilesModified.ShouldBe(2);
        session.UserTurns.ShouldBe(1);
    }

    private const string DenialNote = "Permission denials are tool calls that finished with error code 'denied' or 'rejected' (refused when asked).";

    private SessionInsights.Domain.Sessions.Session ParseOneToolResult(string errorCode)
    {
        var group = Write(
            NewId(),
            Json("session.start", Ts(0), "{}"),
            Json("user.message", Ts(1), """{"content":"hello"}"""),
            Json("tool.execution_start", Ts(2), """{"toolCallId":"tc-1","toolName":"powershell"}"""),
            Json("tool.execution_complete", Ts(2, 1), $$$"""{"toolCallId":"tc-1","success":false,"error":{"code":"{{{errorCode}}}"}}"""));

        return Reader().Parse(group, Now)!;
    }

    [Fact]
    public void Parse_counts_an_interactively_rejected_tool_call_as_a_permission_denial()
    {
        var group = Write(
            NewId(),
            Json("session.start", Ts(0), "{}"),
            Json("user.message", Ts(1), """{"content":"hello"}"""),
            Json("tool.execution_start", Ts(2), """{"toolCallId":"tc-1","toolName":"powershell"}"""),
            // These permission rows have no toolCallId, so they cannot be joined to a tool call and change no count (#434).
            Json("permission.requested", Ts(2, 1), """{"requestId":"pr-1"}"""),
            Json("permission.completed", Ts(2, 2), """{"requestId":"pr-1","result":{"kind":"denied-interactively-by-user"}}"""),
            Json("tool.execution_complete", Ts(2, 3), """{"toolCallId":"tc-1","success":false,"error":{"code":"rejected"}}"""));

        var session = Reader().Parse(group, Now)!;

        session.Guards.ShouldBe([new SessionInsights.Domain.Sessions.GuardItem(SessionInsights.Domain.Sessions.GuardKind.PermissionDenial, "powershell", 1)]);
        session.ToolCallsFailed.ShouldBe(1);
        session.ToolCallsSucceeded.ShouldBe(0);
        session.Notes.ShouldContain(DenialNote);
    }

    [Fact]
    public void Parse_still_counts_a_denied_tool_call_as_a_permission_denial()
    {
        var session = ParseOneToolResult("denied");

        session.GuardTotal.ShouldBe(1);
        session.ToolCallsFailed.ShouldBe(1);
    }

    [Fact]
    public void Parse_does_not_count_an_ordinary_tool_failure_as_a_permission_denial()
    {
        var session = ParseOneToolResult("failure");

        session.GuardTotal.ShouldBe(0);
        session.ToolCallsFailed.ShouldBe(1);
    }

    [Fact]
    public void Parse_does_not_count_a_rejected_tool_call_inside_the_report_turn()
    {
        var group = Write(
            NewId(),
            Json("session.start", Ts(0), "{}"),
            Json("user.message", Ts(1), """{"content":"hello"}"""),
            Json("user.message", Ts(2), $$"""{"content":"{{ReportConstants.Prompt}}"}"""),
            Json("tool.execution_start", Ts(3), """{"toolCallId":"tc-1","toolName":"powershell"}"""),
            Json("tool.execution_complete", Ts(3, 1), """{"toolCallId":"tc-1","success":false,"error":{"code":"rejected"}}"""));

        var session = Reader().Parse(group, Now)!;

        session.GuardTotal.ShouldBe(0);
        session.ToolCallsFailed.ShouldBe(0);
    }

    [Fact]
    public void Parse_without_shutdown_sums_usage_records()
    {
        var id = NewId();
        var group = Write(
            id,
            Json("session.start", Ts(0), "{}"),
            Json("user.message", Ts(1), """{"content":"hi"}"""),
            Json("session.usage_record", Ts(2), """{"usage":{"model":"m1","inputTokens":100,"outputTokens":10,"cacheReadTokens":40,"cacheWriteTokens":0}}"""),
            Json("session.usage_record", Ts(3), """{"usage":{"model":"m1","inputTokens":200,"outputTokens":20,"cacheReadTokens":0,"cacheWriteTokens":0}}"""));

        var session = Reader().Parse(group, Now)!;

        session.Tokens.Output.ShouldBe(30);
        session.Tokens.Total.ShouldBe(330);
        session.Models.ShouldBe(["m1"]);
    }

    // The Copilot SDK documents assistant.usage inputTokens as including both cache counts, so the uncached input is
    // inputTokens - cacheReadTokens - cacheWriteTokens. Anthropic's total_input is input + cache creation + cache read, which
    // is the same rule seen from the other side. The on-disk session.usage_record follows this by analogy only (not proven).
    [Fact]
    public void Parse_takes_copilot_input_tokens_as_including_both_cache_counts()
    {
        var group = Write(
            NewId(),
            Json("session.start", Ts(0), "{}"),
            Json("user.message", Ts(1), """{"content":"hi"}"""),
            Json("session.usage_record", Ts(2), """{"usage":{"model":"m1","inputTokens":1000,"cacheReadTokens":600,"cacheWriteTokens":100,"outputTokens":50}}"""));

        var tokens = Reader().Parse(group, Now)!.Tokens;

        tokens.Input.ShouldBe(300);
        tokens.CacheRead.ShouldBe(600);
        tokens.CacheWrite.ShouldBe(100);
        tokens.Output.ShouldBe(50);
        tokens.Total.ShouldBe(1050);
    }

    [Fact]
    public void Parse_clamps_copilot_uncached_input_at_zero()
    {
        var group = Write(
            NewId(),
            Json("session.start", Ts(0), "{}"),
            Json("user.message", Ts(1), """{"content":"hi"}"""),
            Json("session.usage_record", Ts(2), """{"usage":{"model":"m1","inputTokens":500,"cacheReadTokens":600,"cacheWriteTokens":0,"outputTokens":5}}"""));

        Reader().Parse(group, Now)!.Tokens.Input.ShouldBe(0);
    }

    [Fact]
    public void Parse_counts_only_human_user_messages_as_user_turns()
    {
        var group = Write(
            NewId(),
            Json("session.start", Ts(0), "{}"),
            Json("user.message", Ts(1), """{"content":"Fix the build"}"""),
            Json("user.message", Ts(2), """{"content":"Subagent task","source":"src-41"}""", "agent-x"),
            Json("user.message", Ts(3), """{"content":"System note","source":"system"}"""),
            Json("user.message", Ts(4), """{"content":"Memory note","source":"memory"}"""),
            // synthetic: kills M14
            Json("user.message", Ts(5), """{"content":"Agent only"}""", "agent-y"),
            // synthetic: kills M13
            Json("user.message", Ts(6), """{"content":"Source only","source":"src-5"}"""),
            Json("user.message", Ts(7), """{"content":"Count me","source":""}""", ""));

        var session = Reader().Parse(group, Now)!;

        session.UserTurns.ShouldBe(2);
        session.SkillPrompts.Select(p => p.Text).ShouldBe(["Fix the build", "Count me"]);
    }

    [Fact]
    public void Parse_counts_only_main_agent_turns_as_assistant_turns()
    {
        var group = Write(
            NewId(),
            Json("session.start", Ts(0), "{}"),
            Json("user.message", Ts(1), """{"content":"Fix the build"}"""),
            Json("assistant.turn_start", Ts(2), """{"turnId":"0"}"""),
            Json("assistant.turn_start", Ts(3), """{"turnId":"1"}""", "agent-a"),
            Json("assistant.turn_start", Ts(4), """{"turnId":"2"}""", "agent-b"),
            // An empty agentId and a missing agentId both mean the main agent.
            Json("assistant.turn_start", Ts(5), """{"turnId":"3"}""", ""),
            Json("assistant.turn_start", Ts(6), """{"turnId":"4"}"""),
            Json("user.message", Ts(7), $$"""{"content":"{{ReportConstants.Prompt}}"}"""),
            Json("assistant.turn_start", Ts(8), """{"turnId":"5"}"""),
            Json("assistant.turn_start", Ts(9), """{"turnId":"6"}""", "agent-c"));

        var session = Reader().Parse(group, Now)!;

        session.AssistantTurns.ShouldBe(3);
        session.UserTurns.ShouldBe(1);
    }

    [Fact]
    public void Parse_treats_a_whitespace_agent_id_as_a_subagent_turn()
    {
        var group = Write(
            NewId(),
            Json("session.start", Ts(0), "{}"),
            Json("user.message", Ts(1), """{"content":"Fix the build"}"""),
            Json("assistant.turn_start", Ts(2), """{"turnId":"0"}"""),
            Json("assistant.turn_start", Ts(3), """{"turnId":"1"}""", "  "));

        Reader().Parse(group, Now)!.AssistantTurns.ShouldBe(1);
    }

    [Fact]
    public void Parse_treats_a_non_string_agent_id_as_the_main_agent()
    {
        var group = Write(
            NewId(),
            Json("session.start", Ts(0), "{}"),
            Json("user.message", Ts(1), """{"content":"Fix the build"}"""),
            Json("assistant.turn_start", Ts(2), """{"turnId":"0"}"""),
            $$$"""{"type":"assistant.turn_start","agentId":7,"timestamp":"{{{Ts(3)}}}","data":{"turnId":"1"}}""");

        Reader().Parse(group, Now)!.AssistantTurns.ShouldBe(2);
    }

    [Fact]
    public void Parse_keeps_the_report_window_open_across_a_subagent_prompt()
    {
        var group = Write(
            NewId(),
            Json("session.start", Ts(0), "{}"),
            Json("user.message", Ts(1), """{"content":"real work"}"""),
            Json("session.usage_record", Ts(2), """{"usage":{"model":"m1","inputTokens":100,"outputTokens":10}}"""),
            Json("user.message", Ts(3), $$"""{"content":"{{ReportConstants.Prompt}}"}"""),
            Json("user.message", Ts(4), """{"content":"Subagent task","source":"src-9"}""", "agent-r"),
            Json("session.usage_record", Ts(5), """{"usage":{"model":"m1","inputTokens":5000,"outputTokens":0}}"""),
            Json("tool.execution_start", Ts(6), """{"toolCallId":"tc-r","toolName":"view"}"""),
            Json("tool.execution_complete", Ts(6, 1), """{"toolCallId":"tc-r","success":true}"""));

        var session = Reader().Parse(group, Now)!;

        session.Tokens.Total.ShouldBe(110);
        session.Tools.ShouldBeEmpty();
        session.UserTurns.ShouldBe(1);
    }

    [Fact]
    public void Parse_keeps_the_report_window_open_across_a_resume_until_a_human_prompt()
    {
        var group = Write(
            NewId(),
            Json("session.start", Ts(0), "{}"),
            Json("user.message", Ts(1), """{"content":"real work"}"""),
            Json("user.message", Ts(2), $$"""{"content":"{{ReportConstants.Prompt}}"}"""),
            Json("session.shutdown", Ts(3), "{}"),
            Json("session.start", Ts(4), "{}"),
            Json("user.message", Ts(5), """{"content":"System note","source":"system"}"""),
            Json("session.usage_record", Ts(6), """{"usage":{"model":"m1","inputTokens":700,"outputTokens":0}}"""),
            Json("user.message", Ts(7), """{"content":"more real work"}"""),
            Json("session.usage_record", Ts(8), """{"usage":{"model":"m1","inputTokens":40,"outputTokens":5}}"""));

        Reader().Parse(group, Now)!.Tokens.Total.ShouldBe(45);
    }

    [Fact]
    public void Parse_counts_user_aborts_as_interruptions()
    {
        var group = Write(
            NewId(),
            Json("session.start", Ts(0), "{}"),
            Json("user.message", Ts(1), """{"content":"real work"}"""),
            Json("abort", Ts(2), """{"reason":"user_initiated"}"""),
            Json("abort", Ts(3), """{"reason":"user_abort"}"""),
            Json("abort", Ts(4), """{"reason":"other"}"""),
            // synthetic: kills M18
            Json("abort", Ts(5), """{"reason":"user_initiated"}""", "agent-z"),
            Json("abort", Ts(6), "{}"),
            Json("user.message", Ts(7), $$"""{"content":"{{ReportConstants.Prompt}}"}"""),
            Json("abort", Ts(8), """{"reason":"user_initiated"}"""));

        Reader().Parse(group, Now)!.Interruptions.ShouldBe(2);
    }

    [Fact]
    public void Parse_counts_an_abort_after_a_rejected_tool_as_both()
    {
        var group = Write(
            NewId(),
            Json("session.start", Ts(0), "{}"),
            Json("user.message", Ts(1), """{"content":"real work"}"""),
            Json("tool.execution_start", Ts(2), """{"toolCallId":"tc-1","toolName":"powershell"}"""),
            Json("tool.execution_complete", Ts(2, 1), """{"toolCallId":"tc-1","success":false,"error":{"code":"rejected"}}"""),
            Json("abort", Ts(3), """{"reason":"user_initiated"}"""));

        var session = Reader().Parse(group, Now)!;

        session.Guards.ShouldBe([new SessionInsights.Domain.Sessions.GuardItem(SessionInsights.Domain.Sessions.GuardKind.PermissionDenial, "powershell", 1)]);
        session.Interruptions.ShouldBe(1);
    }

    [Fact]
    public void Parse_takes_the_title_and_fork_flag_from_human_messages_only()
    {
        var titled = Path.Combine(Path.GetTempPath(), "copilot-a", "events.jsonl");
        WriteLines(fs, titled, [
            Json("user.message", Ts(0), """{"content":"Context note","source":"system"}"""),
            Json("user.message", Ts(1), """{"content":"Plan the release"}""")]);
        var forked = Path.Combine(Path.GetTempPath(), "copilot-b", "events.jsonl");
        WriteLines(fs, forked, [
            Json("user.message", Ts(0), """{"content":"Context note","source":"system"}"""),
            Json("user.message", Ts(1), $$"""{"content":"{{ReportConstants.Prompt}}"}""")]);

        var first = Reader().Parse(new SessionFileGroup(NewId(), "", [titled]), Now)!;
        var second = Reader().Parse(new SessionFileGroup(NewId(), "", [forked]), Now)!;

        first.Title.ShouldBe("Plan the release");
        first.LooksLikeReportFork.ShouldBeFalse();
        second.LooksLikeReportFork.ShouldBeTrue();
    }

    [Fact]
    public void Parse_excludes_the_report_turn_from_metrics()
    {
        var id = NewId();
        var group = Write(
            id,
            Json("session.start", Ts(0), "{}"),
            Json("user.message", Ts(1), """{"content":"real work"}"""),
            Json("tool.execution_start", Ts(2), """{"toolCallId":"a","toolName":"view"}"""),
            Json("tool.execution_complete", Ts(2, 1), """{"toolCallId":"a","success":true}"""),
            Json("session.usage_record", Ts(3), """{"usage":{"model":"m1","inputTokens":100,"outputTokens":10}}"""),
            Json("user.message", Ts(4), $$"""{"content":"{{ReportConstants.Prompt}}"}"""),
            Json("tool.execution_start", Ts(5), """{"toolCallId":"b","toolName":"view"}"""),
            Json("tool.execution_complete", Ts(5, 1), """{"toolCallId":"b","success":true}"""),
            Json("session.usage_record", Ts(6), """{"usage":{"model":"m1","inputTokens":9000,"outputTokens":900}}"""));

        var session = Reader().Parse(group, Now)!;

        session.ToolCallTotal.ShouldBe(1);
        session.UserTurns.ShouldBe(1);
        session.Tokens.Total.ShouldBe(110);
    }

    [Fact]
    public void Parse_survives_malformed_and_truncated_lines()
    {
        var id = NewId();
        var group = Write(
            id,
            Json("session.start", Ts(0), "{}"),
            "{ this is not json",
            Json("user.message", Ts(1), """{"content":"hi"}"""),
            """{"type":"user.message","data":{"con""");

        var session = Reader().Parse(group, Now);

        session.ShouldNotBeNull();
        session.UserTurns.ShouldBe(1);
    }

    [Fact]
    public void Parse_treats_repeated_shutdowns_as_cumulative_not_additive()
    {
        var id = NewId();
        const string Metrics = "\"modelMetrics\":{\"m1\":{\"requests\":{\"count\":3,\"cost\":2},\"usage\":{\"inputTokens\":1000,\"outputTokens\":50,\"cacheReadTokens\":600,\"cacheWriteTokens\":100}}}";
        var group = Write(
            id,
            Json("session.start", Ts(0), "{}"),
            Json("session.shutdown", Ts(5), "{\"totalPremiumRequests\":2,\"totalNanoAiu\":1000,\"totalApiDurationMs\":1500," + Metrics + "}"),
            Json("session.shutdown", Ts(6), "{\"totalPremiumRequests\":2,\"totalNanoAiu\":1000,\"totalApiDurationMs\":1500," + Metrics + "}"),
            Json("session.shutdown", Ts(9), "{\"totalPremiumRequests\":5,\"totalNanoAiu\":3000,\"totalApiDurationMs\":4000,\"modelMetrics\":{\"m1\":{\"requests\":{\"count\":7,\"cost\":5},\"usage\":{\"inputTokens\":2000,\"outputTokens\":80,\"cacheReadTokens\":600,\"cacheWriteTokens\":100}}}}"));

        var session = Reader().Parse(group, Now)!;

        session.Cost!.PremiumRequests.ShouldBe(5);
        session.Cost.NanoAiu.ShouldBe(3000);
        session.ApiDurationMs.ShouldBe(4000);
        session.ApiRequestCount.ShouldBe(7);
        session.Tokens.Output.ShouldBe(80);
        session.Tokens.Total.ShouldBe(2000 - 700 + 80 + 700);
    }

    [Fact]
    public void Parse_counts_the_turns_of_subagents_apart_from_the_main_agent()
    {
        var group = Write(
            NewId(),
            Json("session.start", Ts(0), "{}"),
            Json("user.message", Ts(1), """{"content":"Fix the build"}"""),
            // Main agent: a missing, an empty and a non-string agentId.
            Json("assistant.turn_start", Ts(2), """{"turnId":"0"}"""),
            Json("assistant.turn_start", Ts(3), """{"turnId":"1"}"""),
            Json("assistant.turn_start", Ts(4), """{"turnId":"2"}"""),
            Json("assistant.turn_start", Ts(5), """{"turnId":"3"}""", ""),
            $$$"""{"type":"assistant.turn_start","agentId":7,"timestamp":"{{{Ts(6)}}}","data":{"turnId":"4"}}""",
            // Subagents: a non-empty string agentId.
            Json("assistant.turn_start", Ts(7), """{"turnId":"5"}""", "agent-a"),
            Json("assistant.turn_start", Ts(8), """{"turnId":"6"}""", "agent-a"),
            Json("assistant.turn_start", Ts(9), """{"turnId":"7"}""", "agent-b"),
            // Inside a report turn nothing is counted, subagent turns included.
            Json("user.message", Ts(10), $$"""{"content":"{{ReportConstants.Prompt}}"}"""),
            Json("assistant.turn_start", Ts(11), """{"turnId":"8"}""", "agent-c"));

        var session = Reader().Parse(group, Now)!;

        session.AssistantTurns.ShouldBe(5);
        session.SubagentAssistantTurns.ShouldBe(3);
        (session.AssistantTurns + session.SubagentAssistantTurns).ShouldBe(8, "every turn start outside the report turn is either main or subagent");
    }

    [Theory]
    [InlineData("denied-interactively-by-user", "human_response", "rejected")]
    [InlineData("denied-no-approval-rule-and-could-not-request-from-user", "unattended_fallback", "denied")]
    [InlineData("denied-interactively-by-user", "unattended_fallback", "denied")] // the 1.0.103 shape
    public void Parse_keeps_the_denial_count_when_a_permission_event_records_the_refusal(string kind, string source, string errorCode)
    {
        var group = Write(
            NewId(),
            Json("session.start", Ts(0), "{}"),
            Json("user.message", Ts(1), """{"content":"hello"}"""),
            Json("tool.execution_start", Ts(2), """{"toolCallId":"tc-1","toolName":"powershell"}"""),
            Json("permission.completed", Ts(2, 1), $$$"""{"requestId":"pr-1","toolCallId":"tc-1","result":{"kind":"{{{kind}}}"},"decisionSource":"{{{source}}}"}"""),
            Json("tool.execution_complete", Ts(2, 2), $$$"""{"toolCallId":"tc-1","success":false,"error":{"code":"{{{errorCode}}}"}}"""));

        var session = Reader().Parse(group, Now)!;

        session.Guards.ShouldBe([new SessionInsights.Domain.Sessions.GuardItem(SessionInsights.Domain.Sessions.GuardKind.PermissionDenial, "powershell", 1)]);
        session.ToolCallsFailed.ShouldBe(1);
        session.Interruptions.ShouldBe(0);
    }

    [Fact]
    public void Parse_does_not_count_a_permission_denial_whose_tool_call_never_finishes()
    {
        var group = Write(
            NewId(),
            Json("session.start", Ts(0), "{}"),
            Json("user.message", Ts(1), """{"content":"hello"}"""),
            Json("tool.execution_start", Ts(2), """{"toolCallId":"tc-1","toolName":"powershell"}"""),
            Json("permission.completed", Ts(2, 1), """{"requestId":"pr-1","toolCallId":"tc-1","result":{"kind":"denied-interactively-by-user"},"decisionSource":"human_response"}"""));

        var session = Reader().Parse(group, Now)!;

        session.GuardTotal.ShouldBe(0);
        session.ToolCallsFailed.ShouldBe(0);
    }

    [Fact]
    public void Parse_does_not_count_a_permission_cancelled_by_an_abort()
    {
        var group = Write(
            NewId(),
            Json("session.start", Ts(0), "{}"),
            Json("user.message", Ts(1), """{"content":"hello"}"""),
            Json("tool.execution_start", Ts(2), """{"toolCallId":"tc-2","toolName":"create"}"""),
            Json("abort", Ts(2, 1), """{"reason":"user_initiated"}"""),
            Json("permission.completed", Ts(2, 2), """{"requestId":"pr-2","toolCallId":"tc-2","result":{"kind":"cancelled","reason":"Session aborted"}}"""));

        var session = Reader().Parse(group, Now)!;

        session.GuardTotal.ShouldBe(0);
        session.Interruptions.ShouldBe(1);
    }

    [Fact]
    public void Parse_never_reads_permission_requested()
    {
        var group = Write(
            NewId(),
            Json("session.start", Ts(0), "{}"),
            Json("user.message", Ts(1), """{"content":"hello"}"""),
            Json("permission.requested", Ts(9), """{"requestId":"pr-1","permissionRequest":{"fullCommandText":"made-up command"}}"""));

        Reader().Parse(group, Now)!.LastActivityAt.ShouldBe(DateTimeOffset.Parse(Ts(1)));
    }

    [Fact]
    public void Parse_does_not_let_a_permission_event_move_the_session_times()
    {
        var group = Write(
            NewId(),
            Json("session.start", Ts(0), "{}"),
            Json("user.message", Ts(1), """{"content":"hello"}"""),
            Json("tool.execution_start", Ts(2), """{"toolCallId":"tc-1","toolName":"powershell"}"""),
            Json("tool.execution_complete", Ts(2, 1), """{"toolCallId":"tc-1","success":false,"error":{"code":"denied"}}"""),
            Json("permission.completed", Ts(9), """{"requestId":"pr-1","toolCallId":"tc-1","result":{"kind":"approved"},"decisionSource":"human_response"}"""));

        var session = Reader().Parse(group, Now)!;

        session.LastActivityAt.ShouldBe(DateTimeOffset.Parse(Ts(2, 1)));
        session.GuardTotal.ShouldBe(1);
    }

    [Theory]
    [InlineData("approved")]
    [InlineData("approved-for-location")] // synthetic (SDK-documented kind)
    [InlineData("approved-read-only-for-session")] // synthetic (SDK-documented kind)
    public void Parse_keeps_an_approved_permission_out_of_the_denial_count(string kind)
    {
        var group = Write(
            NewId(),
            Json("session.start", Ts(0), "{}"),
            Json("user.message", Ts(1), """{"content":"hello"}"""),
            Json("tool.execution_start", Ts(2), """{"toolCallId":"tc-1","toolName":"powershell"}"""),
            Json("permission.completed", Ts(2, 1), $$$"""{"requestId":"pr-1","toolCallId":"tc-1","result":{"kind":"{{{kind}}}"},"decisionSource":"human_response"}"""),
            Json("tool.execution_complete", Ts(2, 2), """{"toolCallId":"tc-1","success":true}"""));

        var session = Reader().Parse(group, Now)!;

        session.GuardTotal.ShouldBe(0);
        session.ToolCallsFailed.ShouldBe(0);
    }

    private const string Person = "human_response";
    private const string Interactive = "denied-interactively-by-user";
    private const string NoApproval = "denied-no-approval-rule-and-could-not-request-from-user";

    private static string Started(int second, string callId) =>
        Json("tool.execution_start", Ts(2, second), $$$"""{"toolCallId":"{{{callId}}}","toolName":"powershell"}""");

    private static string Result(int second, string callId, string errorCode) =>
        Json("tool.execution_complete", Ts(2, second), $$$"""{"toolCallId":"{{{callId}}}","success":false,"error":{"code":"{{{errorCode}}}"}}""");

    /// <summary>A permission.completed line; a null kind leaves out the result, a null source leaves out decisionSource, a null callId leaves out toolCallId.</summary>
    private static string Decided(int second, string? callId, string? kind, string? source)
    {
        var parts = new System.Collections.Generic.List<string> { "\"requestId\":\"pr-1\"" };
        if (callId is not null)
        {
            parts.Add($"\"toolCallId\":\"{callId}\"");
        }

        if (kind is not null)
        {
            parts.Add($"\"result\":{{\"kind\":\"{kind}\"}}");
        }

        if (source is not null)
        {
            parts.Add($"\"decisionSource\":\"{source}\"");
        }

        return Json("permission.completed", Ts(2, second), "{" + string.Join(",", parts) + "}");
    }

    [Fact]
    public void Parse_HookOutputThatDenies_IsARunThatDidNotFailAndABlock()
    {
        var session = ParseEvents(
            Json("hook.start", Ts(4), """{"hookInvocationId":"h1","hookType":"preToolUse"}"""),
            Json("hook.end", Ts(4, 1), """{"hookInvocationId":"h1","hookType":"preToolUse","success":true,"output":{"permissionDecision":"deny"}}"""));

        (session.HookTotal, session.HookFailed).ShouldBe((1, 0));
        session.Guards.ShouldHaveSingleItem().Kind.ShouldBe(SessionInsights.Domain.Sessions.GuardKind.BlockedHook);
    }

    private SessionInsights.Domain.Sessions.Session ParseEvents(params string[] events) =>
        Reader().Parse(
            Write(
                NewId(),
                [Json("session.start", Ts(0), "{}"), Json("user.message", Ts(1), """{"content":"hello"}"""), .. events]),
            Now)!;

    [Fact]
    public void Parse_attributes_a_refusal_by_a_person()
    {
        var session = ParseEvents(Started(0, "tc-1"), Decided(1, "tc-1", Interactive, Person), Result(2, "tc-1", "rejected"));

        session.PermissionDenialsByDecider.ShouldBe(new PermissionDenialSplit(1, 0, 0));
    }

    [Theory]
    [InlineData(NoApproval, "unattended_fallback", "denied")]
    [InlineData(Interactive, "unattended_fallback", "denied")] // the 1.0.103 shape
    [InlineData("denied-by-rules", "host_policy", "denied")] // synthetic (SDK-documented kind)
    [InlineData("denied-by-content-exclusion-policy", "host_policy", "denied")] // synthetic (SDK-documented kind)
    [InlineData("denied-by-permission-request-hook", "some_future_source", "denied")] // synthetic (SDK-documented kind, unknown source)
    public void Parse_attributes_an_automatic_refusal(string kind, string source, string errorCode)
    {
        var session = ParseEvents(Started(0, "tc-1"), Decided(1, "tc-1", kind, source), Result(2, "tc-1", errorCode));

        session.PermissionDenialsByDecider.ShouldBe(new PermissionDenialSplit(0, 1, 0));
    }

    [Theory]
    [InlineData("rejected")]
    [InlineData("denied")]
    public void Parse_marks_a_denial_without_a_permission_event_as_not_recorded(string errorCode)
    {
        var session = ParseEvents(Started(0, "tc-1"), Result(1, "tc-1", errorCode));

        session.PermissionDenialsByDecider.ShouldBe(new PermissionDenialSplit(0, 0, 1));
    }

    [Fact]
    public void Parse_marks_a_denial_whose_permission_event_has_no_result_kind_as_not_recorded()
    {
        var session = ParseEvents(Started(0, "tc-1"), Decided(1, "tc-1", null, Person), Result(2, "tc-1", "rejected"));

        session.PermissionDenialsByDecider.ShouldBe(new PermissionDenialSplit(0, 0, 1));
    }

    [Fact]
    public void Parse_marks_a_denial_whose_permission_event_has_no_decision_source_as_not_recorded()
    {
        var session = ParseEvents(Started(0, "tc-1"), Decided(1, "tc-1", Interactive, null), Result(2, "tc-1", "rejected"));

        session.PermissionDenialsByDecider.ShouldBe(new PermissionDenialSplit(0, 0, 1));
    }

    [Theory]
    [InlineData("approved", Person, "denied")]
    [InlineData("cancelled", null, "denied")]
    [InlineData("denied-some-future-kind", Person, "rejected")] // synthetic (not an SDK kind)
    public void Parse_ignores_a_non_denial_permission_event_for_the_split(string kind, string? source, string errorCode)
    {
        var session = ParseEvents(Started(0, "tc-1"), Decided(1, "tc-1", kind, source), Result(2, "tc-1", errorCode));

        session.PermissionDenialsByDecider.ShouldBe(new PermissionDenialSplit(0, 0, 1));
        session.GuardTotal.ShouldBe(1);
    }

    [Fact]
    public void Parse_splits_every_counted_denial_exactly_once()
    {
        var session = ParseEvents(
            Started(0, "tc-1"), Decided(1, "tc-1", Interactive, Person), Result(2, "tc-1", "rejected"),
            Started(3, "tc-2"), Decided(4, "tc-2", NoApproval, "unattended_fallback"), Result(5, "tc-2", "denied"),
            Started(6, "tc-3"), Result(7, "tc-3", "denied"),
            Started(8, "tc-4"), Decided(9, "tc-4", Interactive, null), Result(10, "tc-4", "rejected"),
            Started(11, "tc-5"), Decided(12, "tc-5", "approved", Person), Result(13, "tc-5", "denied"));

        session.PermissionDenialsByDecider.ShouldBe(new PermissionDenialSplit(1, 1, 3));
        session.Guards.Where(g => g.Kind == SessionInsights.Domain.Sessions.GuardKind.PermissionDenial).Sum(g => g.Count).ShouldBe(5);
    }

    [Fact]
    public void Parse_attributes_a_refusal_whose_permission_event_comes_after_the_tool_result() // synthetic order
    {
        var session = ParseEvents(Started(0, "tc-1"), Result(1, "tc-1", "rejected"), Decided(2, "tc-1", Interactive, Person));

        session.PermissionDenialsByDecider.ShouldBe(new PermissionDenialSplit(1, 0, 0));
    }

    [Fact]
    public void Parse_uses_the_last_denial_event_for_a_tool_call() // synthetic
    {
        var session = ParseEvents(
            Started(0, "tc-1"),
            Decided(1, "tc-1", NoApproval, "unattended_fallback"),
            Decided(2, "tc-1", Interactive, Person),
            Result(3, "tc-1", "rejected"));

        session.PermissionDenialsByDecider.ShouldBe(new PermissionDenialSplit(1, 0, 0));
    }

    [Fact]
    public void Parse_lets_a_later_denial_event_without_a_source_make_the_call_not_recorded() // synthetic
    {
        var session = ParseEvents(
            Started(0, "tc-1"),
            Decided(1, "tc-1", Interactive, Person),
            Decided(2, "tc-1", Interactive, null),
            Result(3, "tc-1", "rejected"));

        session.PermissionDenialsByDecider.ShouldBe(new PermissionDenialSplit(0, 0, 1));
    }

    [Fact]
    public void Parse_leaves_report_turn_denials_out_of_the_split()
    {
        var session = ParseEvents(
            Json("user.message", Ts(1, 30), $$"""{"content":"{{ReportConstants.Prompt}}"}"""),
            Started(31, "tc-1"), Decided(32, "tc-1", Interactive, Person), Result(33, "tc-1", "rejected"));

        session.PermissionDenialsByDecider.ShouldBe(new PermissionDenialSplit(0, 0, 0));
        session.GuardTotal.ShouldBe(0);
    }

    [Fact]
    public void Parse_does_not_join_a_permission_event_without_a_tool_call_id()
    {
        var session = ParseEvents(Started(0, "tc-1"), Decided(1, null, Interactive, Person), Result(2, "tc-1", "rejected"));

        session.PermissionDenialsByDecider.ShouldBe(new PermissionDenialSplit(0, 0, 1));
    }

    [Fact]
    public void Parse_gives_an_empty_split_to_a_session_without_denials()
    {
        var session = ParseEvents(
            Started(0, "tc-1"),
            Json("tool.execution_complete", Ts(2, 1), """{"toolCallId":"tc-1","success":true}"""));

        session.PermissionDenialsByDecider.ShouldBe(new PermissionDenialSplit(0, 0, 0));
    }

    [Fact]
    public void Discover_ignores_non_guid_folders()
    {
        fs.AddFile($@"{CopilotRoot}\.session-operation-locks\events.jsonl", new MockFileData("{}"));
        Reader().Discover().ShouldBeEmpty();
    }

    [Fact]
    public void Parse_UnreadableTranscript_LogsTypeOnly()
    {
        const string sentinel = "sentinel-user-4f2a";
        var id = NewId();
        var path = $@"C:\Users\{sentinel}\.copilot\session-state\{id}\events.jsonl";
        WriteLines(fs, path, [Json("user.message", Ts(0), """{"content":"Review the diff"}""")]);
        fs.GetFile(path).AllowedFileShare = FileShare.None;
        path.ShouldContain(sentinel);
        var logger = new ListLogger<CopilotSessionReader>();

        var result = Reader(logger).Parse(new SessionFileGroup(id, "", [path]), Now);

        result.ShouldBeNull();
        var entry = logger.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Warning);
        entry.Exception.ShouldBeNull(); // an exception object would put the transcript path and user name in the log
        entry.Properties["ExceptionType"].ShouldBe(nameof(IOException));
        logger.AllText().ShouldNotContain(text => text.Contains(sentinel, StringComparison.Ordinal));
    }

    [Fact]
    public void Parse_ReadableTranscript_LogsNoWarning()
    {
        var id = NewId();
        var path = $@"C:\Users\sentinel-user-4f2a\.copilot\session-state\{id}\events.jsonl";
        WriteLines(fs, path, [Json("user.message", Ts(0), """{"content":"Review the diff"}""")]);
        var logger = new ListLogger<CopilotSessionReader>();

        Reader(logger).Parse(new SessionFileGroup(id, "", [path]), Now).ShouldNotBeNull();

        logger.Entries.ShouldBeEmpty();
    }
}
