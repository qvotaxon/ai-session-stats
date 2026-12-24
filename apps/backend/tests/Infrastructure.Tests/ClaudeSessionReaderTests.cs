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
using static SessionInsights.Infrastructure.Tests.TestSupport;

namespace SessionInsights.Infrastructure.Tests;

public sealed class ClaudeSessionReaderTests
{
    private readonly MockFileSystem fs = new();

    private ClaudeSessionReader Reader() => new(fs, Options(), NullLogger<ClaudeSessionReader>.Instance, System.TimeProvider.System, new SessionInsights.Application.Snapshots.ContributionIdBuilder());

    private ClaudeSessionReader Reader(ListLogger<ClaudeSessionReader> logger) => new(fs, Options(), logger, System.TimeProvider.System, new SessionInsights.Application.Snapshots.ContributionIdBuilder());

    private static string User(int minute, string text, string kind = "human", string extra = "") =>
        $$$"""{"type":"user","timestamp":"{{{Ts(minute)}}}","cwd":"C:\\work\\demo","origin":{"kind":"{{{kind}}}"}{{{extra}}},"message":{"role":"user","content":"{{{text}}}"}}""";

    private static string Assistant(int minute, string msgId, string tools = "", int output = 10) =>
        $$$"""{"type":"assistant","timestamp":"{{{Ts(minute)}}}","message":{"id":"{{{msgId}}}","model":"claude-x","usage":{"input_tokens":5,"output_tokens":{{{output}}},"cache_read_input_tokens":100,"cache_creation_input_tokens":20},"content":[{{{tools}}}]}}""";

    private SessionFileGroup Write(string id, params string[] lines)
    {
        WriteLines(fs, $@"{ClaudeRoot}\proj\{id}.jsonl", lines);
        return Reader().Discover().Single(g => g.SessionId == id);
    }

    [Fact]
    public void Parse_ignores_nonhuman_workflow_requests()
    {
        var id = NewId();
        var root = Path.Combine(Path.GetTempPath(), "claude");
        var main = Path.Combine(root, $"{id}.jsonl");
        var subagent = Path.Combine(root, id, "subagents", "agent-1.jsonl");
        WriteLines(fs, main, [
            User(0, "Review the diff"),
            User(1, "Review the pull request", kind: "hook"),
            User(2, "Review the changes", extra: ""","isMeta":true"""),
            User(3, ReportConstants.Prompt),
            User(4, "Build a dashboard feature")]);
        WriteLines(fs, subagent, [User(5, "Review the PR")]);
        var group = new SessionFileGroup(id, "", [main, subagent]);

        var session = Reader().Parse(group, Now)!;
        session.SkillPrompts.Select(prompt => prompt.Text).ShouldBe(["Review the diff", "Build a dashboard feature"]);
    }

    [Fact]
    public void Parse_counts_tokens_once_per_message_and_tools_hooks_guards()
    {
        var id = NewId();
        var group = Write(
            id,
            User(0, "hello"),
            Assistant(1, "m1", """{"type":"tool_use","id":"t1","name":"Bash"}"""),
            Assistant(1, "m1", """{"type":"tool_use","id":"t2","name":"Read"}"""),
            """{"type":"user","timestamp":"2026-01-10T10:02:00.000Z","message":{"content":[{"type":"tool_result","tool_use_id":"t1","is_error":true}]}}""",
            """{"type":"user","timestamp":"2026-01-10T10:02:01.000Z","message":{"content":[{"type":"tool_result","tool_use_id":"t2","is_error":false}]}}""",
            $$$"""{"type":"attachment","timestamp":"{{{Ts(3)}}}","attachment":{"type":"hook_success","hookEvent":"Stop","hookName":"Stop","exitCode":"0","durationMs":12}}""",
            $$$"""{"type":"attachment","timestamp":"{{{Ts(3, 5)}}}","attachment":{"type":"hook_blocking_error","hookEvent":"PreToolUse","hookName":"PreToolUse:Bash"}}""",
            $$"""{"type":"ai-title","aiTitle":"Nice title"}""");

        var session = Reader().Parse(group, Now)!;

        session.Tokens.Output.ShouldBe(10, "assistant lines sharing a message id are one API response");
        session.Tokens.Total.ShouldBe(135);
        session.ToolCallsSucceeded.ShouldBe(1);
        session.ToolCallsFailed.ShouldBe(1);
        session.HookTotal.ShouldBe(2);
        session.GuardTotal.ShouldBe(1);
        session.Title.ShouldBe("Nice title");
        session.Project.ShouldBe("demo");
        session.Cwd.ShouldBe(@"C:\work\demo");
        session.LooksLikeReportFork.ShouldBeFalse();
    }

    [Fact]
    public void Parse_aggregates_subagent_files_into_the_parent()
    {
        var id = NewId();
        var group = Write(id, User(0, "hello"), Assistant(1, "m1"));
        WriteLines(fs, $@"{ClaudeRoot}\proj\{id}\subagents\agent-1.jsonl", [Assistant(2, "s1", output: 90)]);
        group = Reader().Discover().Single(g => g.SessionId == id);

        var session = Reader().Parse(group, Now)!;

        session.SubagentTotal.ShouldBe(1);
        session.Tokens.Output.ShouldBe(100);
        Reader().Discover().Count.ShouldBe(1, "subagent files are never listed as sessions of their own");
    }

    [Fact]
    public void Parse_counts_only_main_transcript_messages_as_assistant_turns()
    {
        var id = NewId();
        Write(id, User(0, "hello"), Assistant(1, "m1"), Assistant(2, "m2"));
        WriteLines(fs, $@"{ClaudeRoot}\proj\{id}\subagents\agent-1.jsonl", [Assistant(3, "s1"), Assistant(4, "s2")]);
        var group = Reader().Discover().Single(g => g.SessionId == id);

        var session = Reader().Parse(group, Now)!;

        session.AssistantTurns.ShouldBe(2);
        session.ApiRequestCount.ShouldBe(4);
    }

    [Fact]
    public void Parse_skips_title_only_stub_files()
    {
        var id = NewId();
        var group = Write(id, """{"type":"ai-title","aiTitle":"Stub"}""", """{"type":"agent-name","agentName":"Stub"}""");

        Reader().Parse(group, Now).ShouldBeNull();
    }

    [Fact]
    public void Parse_prefers_custom_title_and_captures_latest_recap()
    {
        var id = NewId();
        var group = Write(
            id,
            User(0, "work"),
            Assistant(1, "m1"),
            """{"type":"ai-title","aiTitle":"Generated"}""",
            """{"type":"custom-title","customTitle":"My Name"}""",
            """{"type":"system","subtype":"away_summary","content":"first recap","timestamp":"2026-01-01T00:00:05Z"}""",
            """{"type":"system","subtype":"away_summary","content":"second recap","timestamp":"2026-01-01T00:00:06Z"}""");

        var session = Reader().Parse(group, Now)!;

        session.Title.ShouldBe("My Name");
        session.Recap.ShouldBe("second recap");
    }

    // Rows below carry no `origin` unless `extra` adds one, as the real wrapper, marker and summary rows do.
    private static string Plain(int minute, string text, string extra = "") =>
        $$$"""{"type":"user","timestamp":"{{{Ts(minute)}}}","cwd":"C:\\work\\demo"{{{extra}}},"message":{"role":"user","content":"{{{text}}}"}}""";

    private static string Blocks(int minute, string text, string extra = "") =>
        $$$"""{"type":"user","timestamp":"{{{Ts(minute)}}}","cwd":"C:\\work\\demo"{{{extra}}},"message":{"role":"user","content":[{"type":"text","text":"{{{text}}}"}]}}""";

    private const string HumanOrigin = ",\"origin\":{\"kind\":\"human\"}";
    private const string Headless = ",\"promptSource\":\"sdk\",\"entrypoint\":\"sdk-cli\"";
    private const string Cli = ",\"entrypoint\":\"cli\"";
    private const string CompactSummary = ",\"isCompactSummary\":true,\"isVisibleInTranscriptOnly\":true";
    private const string SlashWrapper = "<command-name>/model</command-name><command-args></command-args>";
    private const string InterruptForm1 = "[Request interrupted by user]";
    private const string InterruptForm2 = "[Request interrupted by user for tool use]";

    [Fact]
    public void Parse_keeps_a_slash_command_as_title_source()
    {
        var group = Write(NewId(), Plain(0, SlashWrapper), Assistant(1, "m1"), User(2, "Add a login page"));

        var session = Reader().Parse(group, Now)!;

        session.Title.ShouldBe(SessionInsights.Domain.Sessions.Session.TruncateTitle(SlashWrapper));
    }

    [Fact]
    public void Parse_still_flags_a_headless_report_fork_without_origin()
    {
        var group = Write(
            NewId(),
            User(0, "Add a login page", extra: Cli),
            Assistant(1, "m1"),
            Plain(2, ReportConstants.Prompt, Headless));

        Reader().Parse(group, Now)!.LooksLikeReportFork.ShouldBeTrue();
    }

    [Fact]
    public void Parse_counts_a_headless_prompt_without_origin()
    {
        var group = Write(NewId(), Plain(0, "Run the tests", Headless), Assistant(1, "m1"));

        var session = Reader().Parse(group, Now)!;

        session.UserTurns.ShouldBe(1);
        session.SkillPrompts.Select(p => p.Text).ShouldBe(["Run the tests"]);
    }

    [Fact]
    public void Parse_keeps_typed_prompts_that_start_with_a_tag_or_marker_text()
    {
        var group = Write(
            NewId(),
            User(0, "[Image #1] Make this button blue"),
            User(1, "<pasted_content>made-up pasted text</pasted_content> Summarise this"),
            // synthetic: kills M22
            User(2, "<ide_opened_file>demo.cs</ide_opened_file> Explain this"),
            // synthetic: kills M5
            User(3, "[Request interrupted by user] happened again, please continue"),
            Assistant(4, "m1"));

        var session = Reader().Parse(group, Now)!;

        session.UserTurns.ShouldBe(4);
        session.SkillPrompts.Count.ShouldBe(4);
    }

    // A user row whose content is several text blocks, as the IDE extension writes a prompt opened from an editor.
    private static string TextBlocks(int minute, params string[] texts)
    {
        var blocks = string.Join(",", texts.Select(t => "{\"type\":\"text\",\"text\":\"" + t + "\"}"));
        return $$$"""{"type":"user","timestamp":"{{{Ts(minute)}}}","cwd":"C:\\work\\demo","origin":{"kind":"human"},"message":{"role":"user","content":[{{{blocks}}}]}}""";
    }

    // synthetic: the real tag shape of an IDE context block, with a made-up path and code
    private const string IdeOpenedFile = "<ide_opened_file>The user opened the file /made-up/dir/Secret.cs in the IDE. This may or may not be related to the current task.</ide_opened_file>";
    private const string IdeSelection = "<ide_selection>The user selected the lines 1 to 2 from /made-up/dir/Secret.cs: var madeUpSecret = 1;</ide_selection>";

    private static void ShouldNotLeakIdeContext(SessionInsights.Domain.Sessions.Session session)
    {
        session.SkillPrompts.ShouldAllBe(p => !p.Text.Contains("made-up") && !p.Text.Contains("madeUpSecret"));
        session.Title.ShouldNotContain("made-up");
        session.Title.ShouldNotContain("madeUpSecret");
    }

    [Theory]
    [InlineData(IdeOpenedFile)]
    [InlineData(IdeSelection)]
    public void Parse_takes_the_typed_block_after_an_ide_context_block(string ideBlock)
    {
        var group = Write(NewId(), TextBlocks(0, ideBlock, "Add a login page"), Assistant(1, "m1"));

        var session = Reader().Parse(group, Now)!;

        session.UserTurns.ShouldBe(1);
        session.SkillPrompts.Select(p => p.Text).ShouldBe(["Add a login page"]);
        session.Title.ShouldBe("Add a login page");
        ShouldNotLeakIdeContext(session);
    }

    [Fact]
    public void Parse_keeps_an_ide_only_message_as_today()
    {
        var group = Write(NewId(), TextBlocks(0, IdeOpenedFile), Assistant(1, "m1"));

        var session = Reader().Parse(group, Now)!;

        session.UserTurns.ShouldBe(1);
        session.SkillPrompts.Select(p => p.Text).ShouldBe([IdeOpenedFile]);
    }

    [Fact]
    public void Parse_keeps_a_typed_block_that_starts_with_a_tag_like_string()
    {
        var group = Write(
            NewId(),
            // a human prompt that is not an IDE block stays the first block, also when a second text block follows
            TextBlocks(0, "<todo-note> Fix the sort order", "Second typed block"),
            TextBlocks(1, IdeOpenedFile, "<b>Bold</b> prompt after the IDE block"),
            Assistant(2, "m1"));

        var session = Reader().Parse(group, Now)!;

        session.UserTurns.ShouldBe(2);
        session.SkillPrompts.Select(p => p.Text).ShouldBe(["<todo-note> Fix the sort order", "<b>Bold</b> prompt after the IDE block"]);
    }

    [Fact]
    public void Parse_takes_the_first_typed_block_not_the_last()
    {
        var group = Write(
            NewId(),
            TextBlocks(0, IdeOpenedFile, "First typed block", "Second typed block"),
            TextBlocks(1, "Typed before the IDE block", IdeSelection),
            Assistant(2, "m1"));

        var session = Reader().Parse(group, Now)!;

        session.UserTurns.ShouldBe(2);
        session.SkillPrompts.Select(p => p.Text).ShouldBe(["First typed block", "Typed before the IDE block"]);
    }

    // The typed block of an IDE-opened prompt is judged like a single-block prompt (owner-confirmed routing).
    [Fact]
    public void Parse_judges_the_typed_block_after_an_ide_block_as_an_interrupt_marker()
    {
        var group = Write(NewId(), TextBlocks(0, IdeOpenedFile, InterruptForm1), Assistant(1, "m1"));

        var session = Reader().Parse(group, Now)!;

        session.UserTurns.ShouldBe(0);
        session.Interruptions.ShouldBe(1);
    }

    [Fact]
    public void Parse_judges_the_typed_block_after_an_ide_block_as_a_command_row()
    {
        var group = Write(NewId(), TextBlocks(0, IdeOpenedFile, SlashWrapper), Assistant(1, "m1"));

        var session = Reader().Parse(group, Now)!;

        session.UserTurns.ShouldBe(0);
        session.Title.ShouldBe("/model");
    }

    [Fact]
    public void Parse_judges_the_typed_block_after_an_ide_block_as_a_report_turn()
    {
        var group = Write(NewId(), TextBlocks(0, IdeOpenedFile, ReportConstants.Prompt), Assistant(1, "m1"));

        var session = Reader().Parse(group, Now)!;

        session.UserTurns.ShouldBe(0);
        session.LooksLikeReportFork.ShouldBeTrue();
    }

    [Fact]
    public void Parse_skips_blank_blocks_when_looking_for_the_typed_block()
    {
        var group = Write(NewId(), TextBlocks(0, IdeOpenedFile, "", "Add a login page"), Assistant(1, "m1"));

        var session = Reader().Parse(group, Now)!;

        session.UserTurns.ShouldBe(1);
        session.SkillPrompts.Select(p => p.Text).ShouldBe(["Add a login page"]);
        session.Title.ShouldBe("Add a login page");
    }

    [Fact]
    public void Parse_treats_an_ide_block_followed_by_a_blank_block_as_ide_only()
    {
        var group = Write(NewId(), TextBlocks(0, IdeOpenedFile, "   "), Assistant(1, "m1"));

        var session = Reader().Parse(group, Now)!;

        session.UserTurns.ShouldBe(1);
        session.SkillPrompts.Select(p => p.Text).ShouldBe([IdeOpenedFile]);
    }

    [Theory]
    [InlineData("<ide_note> typed by user")]
    [InlineData("<ide_note>typed by user</ide_other>")]
    public void Parse_keeps_a_typed_block_that_is_not_the_full_shape_of_an_ide_block(string typed)
    {
        var group = Write(NewId(), TextBlocks(0, IdeOpenedFile, typed), Assistant(1, "m1"));

        var session = Reader().Parse(group, Now)!;

        session.UserTurns.ShouldBe(1);
        session.SkillPrompts.Select(p => p.Text).ShouldBe([typed]);
        ShouldNotLeakIdeContext(session);
    }

    [Fact]
    public void Parse_keeps_a_typed_block_in_other_letter_case_as_typed()
    {
        const string typed = "<IDE_note>typed by user</IDE_note>";
        var group = Write(NewId(), TextBlocks(0, IdeOpenedFile, typed), Assistant(1, "m1"));

        Reader().Parse(group, Now)!.SkillPrompts.Select(p => p.Text).ShouldBe([typed]);
    }

    // Known limitation: a typed block of exactly the full shape of an IDE block is taken as IDE context.
    [Fact]
    public void Parse_takes_a_typed_block_of_the_full_ide_shape_as_ide_context()
    {
        var group = Write(NewId(), TextBlocks(0, IdeOpenedFile, "<ide_note>typed by user</ide_note>"), Assistant(1, "m1"));

        var session = Reader().Parse(group, Now)!;

        session.UserTurns.ShouldBe(1);
        session.SkillPrompts.Select(p => p.Text).ShouldBe([IdeOpenedFile]);
    }

    [Fact]
    public void Parse_keeps_the_blank_first_block_when_the_rest_is_ide_context()
    {
        var group = Write(NewId(), TextBlocks(0, "", IdeOpenedFile), Assistant(1, "m1"));

        var session = Reader().Parse(group, Now)!;

        session.UserTurns.ShouldBe(1);
        ShouldNotLeakIdeContext(session);
    }

    [Fact]
    public void Parse_skips_every_leading_ide_block_and_ignores_surrounding_whitespace()
    {
        var group = Write(
            NewId(),
            TextBlocks(0, IdeOpenedFile, IdeSelection, "Add a login page"),
            // spaces before the block and a JSON-escaped newline after it
            TextBlocks(1, "  " + IdeSelection + "\\n", "Run the tests"),
            Assistant(2, "m1"));

        var session = Reader().Parse(group, Now)!;

        session.UserTurns.ShouldBe(2);
        session.SkillPrompts.Select(p => p.Text).ShouldBe(["Add a login page", "Run the tests"]);
        ShouldNotLeakIdeContext(session);
    }

    [Fact]
    public void Parse_counts_only_human_prompts_as_user_turns()
    {
        var id = NewId();
        var root = Path.Combine(Path.GetTempPath(), "claude");
        var main = Path.Combine(root, $"{id}.jsonl");
        var subagent = Path.Combine(root, id, "subagents", "agent-1.jsonl");
        WriteLines(fs, main, [
            User(0, "Add a login page"),
            Plain(1, "Summary of earlier work", CompactSummary),
            Blocks(2, InterruptForm1),
            Blocks(3, InterruptForm2),
            Plain(4, SlashWrapper),
            Plain(5, "<command-message>clear</command-message><command-name>/clear</command-name>", HumanOrigin),
            Plain(6, "<local-command-stdout>ok</local-command-stdout>"),
            // synthetic: kills M24
            Plain(7, "<bash-stdout>done</bash-stdout>"),
            Plain(8, "Run the tests", Headless)]);
        WriteLines(fs, subagent, [Blocks(9, InterruptForm1), Blocks(10, InterruptForm2)]);

        var session = Reader().Parse(new SessionFileGroup(id, "", [main, subagent]), Now)!;

        session.UserTurns.ShouldBe(2);
        session.SkillPrompts.Select(p => p.Text).ShouldBe(["Add a login page", "Run the tests"]);
        session.Interruptions.ShouldBe(2, "the two markers of the main file count; the two of the subagent file do not");
    }

    [Fact]
    public void Parse_counts_an_interrupt_after_a_refused_tool_as_both()
    {
        var group = Write(
            NewId(),
            User(0, "Add a login page"),
            Assistant(1, "m1", """{"type":"tool_use","id":"t1","name":"Bash"}"""),
            $$$"""{"type":"user","timestamp":"{{{Ts(2)}}}","permissionDecision":{"decision":"reject","source":"user_reject"},"message":{"content":[{"type":"tool_result","tool_use_id":"t1","is_error":true}]}}""",
            Blocks(3, InterruptForm2));

        var session = Reader().Parse(group, Now)!;

        session.Guards.ShouldBe([new SessionInsights.Domain.Sessions.GuardItem(SessionInsights.Domain.Sessions.GuardKind.PermissionDenial, "Bash", 1)]);
        session.Interruptions.ShouldBe(1);
    }

    private static string DenialRow(int minute, string? uuid) =>
        $$$"""{"type":"user","timestamp":"{{{Ts(minute)}}}",{{{(uuid is null ? "" : $"\"uuid\":\"{uuid}\",")}}}"permissionDecision":{"decision":"reject","source":"user_reject"},"message":{"content":[{"type":"tool_result","tool_use_id":"t1","is_error":true}]}}""";

    private SessionFileGroup WriteWithSubagent(string id, string[] main, string[] subagent)
    {
        WriteLines(fs, $@"{ClaudeRoot}\proj\{id}.jsonl", main);
        WriteLines(fs, $@"{ClaudeRoot}\proj\{id}\subagents\agent-1.jsonl", subagent);
        return Reader().Discover().Single(g => g.SessionId == id);
    }

    [Fact]
    public void Parse_DenialRowInMainAndSubagentFile_CountedOnce()
    {
        var group = WriteWithSubagent(
            NewId(),
            [User(0, "Add a login page"), Assistant(1, "m1", """{"type":"tool_use","id":"t1","name":"Bash"}"""), DenialRow(2, "row-1")],
            [DenialRow(2, "row-1")]);

        var session = Reader().Parse(group, Now)!;

        session.Guards.ShouldBe([new SessionInsights.Domain.Sessions.GuardItem(SessionInsights.Domain.Sessions.GuardKind.PermissionDenial, "Bash", 1)]);
        session.GuardTotal.ShouldBe(1);
    }

    [Fact]
    public void Parse_DenialRowsWithDifferentUuids_BothCounted()
    {
        var group = WriteWithSubagent(
            NewId(),
            [User(0, "Add a login page"), Assistant(1, "m1", """{"type":"tool_use","id":"t1","name":"Bash"}"""), DenialRow(2, "row-1")],
            [DenialRow(3, "row-2")]);

        Reader().Parse(group, Now)!.GuardTotal.ShouldBe(2);
    }

    [Fact]
    public void Parse_DenialRowsWithoutUuid_AreEachCounted()
    {
        var group = WriteWithSubagent(
            NewId(),
            [User(0, "Add a login page"), Assistant(1, "m1", """{"type":"tool_use","id":"t1","name":"Bash"}"""), DenialRow(2, null)],
            [DenialRow(2, null)]);

        Reader().Parse(group, Now)!.GuardTotal.ShouldBe(2, "a row with no uuid cannot be recognised, so it is never merged");
    }

    [Fact]
    public void Parse_has_no_permission_denial_split()
    {
        var group = Write(
            NewId(),
            User(0, "Add a login page"),
            Assistant(1, "m1", """{"type":"tool_use","id":"t1","name":"Bash"}"""),
            $$$"""{"type":"user","timestamp":"{{{Ts(2)}}}","permissionDecision":{"decision":"reject","source":"user_reject"},"message":{"content":[{"type":"tool_result","tool_use_id":"t1","is_error":true}]}}""");

        var session = Reader().Parse(group, Now)!;

        session.GuardTotal.ShouldBe(1);
        session.PermissionDenialsByDecider.ShouldBeNull();
    }

    [Fact]
    public void Parse_flags_a_headless_report_fork_followed_by_non_prompt_rows()
    {
        var group = Write(
            NewId(),
            User(0, "Add a login page", extra: Cli),
            Plain(1, ReportConstants.Prompt, Headless),
            Blocks(2, InterruptForm1),
            Plain(3, "Summary of earlier work", CompactSummary),
            Plain(4, SlashWrapper));

        Reader().Parse(group, Now)!.LooksLikeReportFork.ShouldBeTrue();
    }

    [Theory]
    [InlineData("compaction summary")]
    [InlineData("interrupt marker")]
    public void Parse_flags_a_report_fork_whose_first_row_is_not_a_prompt(string leadingRow)
    {
        var leading = leadingRow == "compaction summary"
            ? Plain(0, "Summary of earlier work", CompactSummary)
            : Blocks(0, InterruptForm1);
        var group = Write(NewId(), leading, User(1, ReportConstants.Prompt, extra: Cli), Assistant(2, "m1"));

        Reader().Parse(group, Now)!.LooksLikeReportFork.ShouldBeTrue();
    }

    [Fact]
    public void Parse_does_not_take_the_title_from_a_compaction_summary()
    {
        var group = Write(NewId(), Plain(0, "Summary of earlier work", CompactSummary), User(1, "Plan the release"), Assistant(2, "m1"));

        Reader().Parse(group, Now)!.Title.ShouldBe("Plan the release");
    }

    [Fact]
    public void Parse_does_not_take_the_title_from_an_interrupt_marker()
    {
        var group = Write(NewId(), Blocks(0, InterruptForm1), User(1, "Plan the release"), Assistant(2, "m1"));

        Reader().Parse(group, Now)!.Title.ShouldBe("Plan the release");
    }

    [Fact]
    public void Parse_flags_a_report_fork_by_first_human_message()
    {
        var id = NewId();
        var group = Write(id, User(0, ReportConstants.Prompt), Assistant(1, "m1"));

        Reader().Parse(group, Now)!.LooksLikeReportFork.ShouldBeTrue();
    }

    [Fact]
    public void Parse_does_not_flag_a_normal_session_that_asked_for_a_report_later()
    {
        var id = NewId();
        var group = Write(id, User(0, "work"), Assistant(1, "m1"), User(2, ReportConstants.Prompt), Assistant(3, "m2"));

        Reader().Parse(group, Now)!.LooksLikeReportFork.ShouldBeFalse();
    }

    [Fact]
    public void Parse_does_not_count_the_reply_to_a_report_prompt_in_a_non_fork_session()
    {
        var group = Write(NewId(), User(0, "work"), Assistant(1, "m1"), User(2, ReportConstants.Prompt), Assistant(3, "m2", output: 7));

        var session = Reader().Parse(group, Now)!;

        session.LooksLikeReportFork.ShouldBeFalse();
        session.AssistantTurns.ShouldBe(1);
        session.UserTurns.ShouldBe(1);
    }

    [Fact]
    public void Parse_does_not_add_the_tokens_of_a_report_reply_in_a_non_fork_session()
    {
        var group = Write(NewId(), User(0, "work"), Assistant(1, "m1"), User(2, ReportConstants.Prompt), Assistant(3, "m2", output: 7));

        var session = Reader().Parse(group, Now)!;

        session.Tokens.Output.ShouldBe(10);
        session.ApiRequestCount.ShouldBe(1);
        session.TokensByModel.Single().Requests.ShouldBe(1);
    }

    [Fact]
    public void Parse_keeps_the_report_turn_open_across_an_interrupt_marker()
    {
        var group = Write(
            NewId(),
            User(0, "work"),
            Assistant(1, "m1"),
            User(2, ReportConstants.Prompt),
            Blocks(3, InterruptForm1),
            Assistant(4, "m2", output: 7),
            User(5, "more work"),
            Blocks(6, InterruptForm1));

        var session = Reader().Parse(group, Now)!;

        session.AssistantTurns.ShouldBe(1);
        session.Tokens.Output.ShouldBe(10);
        session.Interruptions.ShouldBe(1, "only the marker after the next human prompt counts");
    }

    [Fact]
    public void Parse_keeps_the_report_turn_open_across_a_slash_command_row()
    {
        var group = Write(NewId(), User(0, "work"), Assistant(1, "m1"), User(2, ReportConstants.Prompt), Plain(3, SlashWrapper), Assistant(4, "m2", output: 7));

        var session = Reader().Parse(group, Now)!;

        session.AssistantTurns.ShouldBe(1);
        session.UserTurns.ShouldBe(1);
    }

    [Fact]
    public void Parse_leaves_tool_calls_and_permission_denials_of_a_report_turn_out()
    {
        var denied = $$$"""{"type":"user","timestamp":"{{{Ts(4)}}}","permissionDecision":{"decision":"reject","source":"user_reject"},"message":{"content":[{"type":"tool_result","tool_use_id":"t1","is_error":true}]}}""";
        var later = $$$"""{"type":"user","timestamp":"{{{Ts(8)}}}","permissionDecision":{"decision":"reject","source":"user_reject"},"message":{"content":[{"type":"tool_result","tool_use_id":"t2","is_error":true}]}}""";
        var group = Write(
            NewId(),
            User(0, "work"),
            Assistant(1, "m1"),
            User(2, ReportConstants.Prompt),
            Assistant(3, "m2", """{"type":"tool_use","id":"t1","name":"Bash"}"""),
            denied,
            User(6, "more work"),
            Assistant(7, "m3", """{"type":"tool_use","id":"t2","name":"Read"}"""),
            later);

        var session = Reader().Parse(group, Now)!;

        session.ToolCallsSucceeded.ShouldBe(0);
        session.ToolCallsFailed.ShouldBe(1, "only the call after the next human prompt counts");
        session.GuardTotal.ShouldBe(1, "only the denial after the next human prompt counts");
    }

    [Fact]
    public void Parse_decides_a_tool_call_by_the_row_that_started_it()
    {
        var resultIn = $$$"""{"type":"user","timestamp":"{{{Ts(3)}}}","message":{"content":[{"type":"tool_result","tool_use_id":"t1","is_error":false}]}}""";
        var resultAfter = $$$"""{"type":"user","timestamp":"{{{Ts(8)}}}","message":{"content":[{"type":"tool_result","tool_use_id":"t2","is_error":false}]}}""";
        var group = Write(
            NewId(),
            User(0, "work"),
            Assistant(1, "m1", """{"type":"tool_use","id":"t1","name":"Bash"}"""),
            User(2, ReportConstants.Prompt),
            resultIn,
            Assistant(4, "m2", """{"type":"tool_use","id":"t2","name":"Read"}"""),
            User(6, "more work"),
            resultAfter);

        var session = Reader().Parse(group, Now)!;

        session.Tools.Select(t => t.Name).ShouldBe(["Bash"], "a call started before the report turn counts, one started inside does not, and nothing is read as unknown");
        session.ToolCallsSucceeded.ShouldBe(1);
    }

    [Fact]
    public void Parse_call_refused_by_a_hook_without_a_hook_row_is_a_failed_call_and_a_denial_and_no_hook_run()
    {
        var group = Write(
            NewId(),
            User(0, "Add a login page"),
            Assistant(1, "m1", """{"type":"tool_use","id":"t1","name":"Bash"}"""),
            $$$"""{"type":"user","timestamp":"{{{Ts(2)}}}","permissionDecision":{"decision":"reject","source":"hook"},"message":{"content":[{"type":"tool_result","tool_use_id":"t1","is_error":true,"content":"PreToolUse:Bash hook error: made-up refusal"}]}}""");

        var session = Reader().Parse(group, Now)!;

        session.ToolCallsFailed.ShouldBe(1);
        session.Guards.ShouldBe([new SessionInsights.Domain.Sessions.GuardItem(SessionInsights.Domain.Sessions.GuardKind.PermissionDenial, "Bash", 1)]);
        (session.HookTotal, session.HookFailed).ShouldBe((0, 0));
    }

    [Fact]
    public void Parse_leaves_hooks_and_hook_guards_of_a_report_turn_out()
    {
        var stopHook = $$$"""{"type":"system","subtype":"stop_hook_summary","timestamp":"{{{Ts(4)}}}","hookErrors":["boom"],"preventedContinuation":true}""";
        var hookIn = $$$"""{"type":"attachment","timestamp":"{{{Ts(3)}}}","attachment":{"type":"hook_blocking_error","hookEvent":"PreToolUse","hookName":"PreToolUse:Bash"}}""";
        var hookOut = $$$"""{"type":"attachment","timestamp":"{{{Ts(8)}}}","attachment":{"type":"hook_blocking_error","hookEvent":"PreToolUse","hookName":"PreToolUse:Bash"}}""";
        var group = Write(NewId(), User(0, "work"), Assistant(1, "m1"), User(2, ReportConstants.Prompt), hookIn, Assistant(3, "m2"), stopHook, User(6, "more work"), hookOut);

        var session = Reader().Parse(group, Now)!;

        session.HookTotal.ShouldBe(1);
        session.GuardTotal.ShouldBe(1, "only the hook guard after the next human prompt counts");
    }

    [Fact]
    public void Parse_leaves_agent_and_skill_uses_of_a_report_turn_out()
    {
        var group = Write(
            NewId(),
            User(0, "work"),
            Assistant(1, "m1"),
            User(2, ReportConstants.Prompt),
            Assistant(3, "m2", """{"type":"tool_use","id":"t1","name":"Agent","input":{"subagent_type":"reviewer"}},{"type":"tool_use","id":"t2","name":"Skill","input":{"skill":"made-up-skill"}}"""),
            User(6, "more work"),
            Assistant(7, "m3", """{"type":"tool_use","id":"t3","name":"Task","input":{"subagent_type":"planner"}},{"type":"tool_use","id":"t4","name":"Skill","input":{"skill":"later-skill"}}"""));

        var session = Reader().Parse(group, Now)!;

        session.SubagentTotal.ShouldBe(1);
        session.Skills.Select(s => s.Name).ShouldBe(["later-skill"]);
    }

    private static string AssistantWithoutTimestamp(string msgId, int output) =>
        $$$"""{"type":"assistant","message":{"id":"{{{msgId}}}","model":"claude-x","usage":{"input_tokens":5,"output_tokens":{{{output}}},"cache_read_input_tokens":100,"cache_creation_input_tokens":20},"content":[]}}""";

    private static string HumanWithoutTimestamp(string text) =>
        $$$"""{"type":"user","origin":{"kind":"human"},"message":{"role":"user","content":"{{{text}}}"}}""";

    private SessionFileGroup WriteWithSubagent(string[] main, string[] subagent)
    {
        var id = NewId();
        Write(id, main);
        WriteLines(fs, $@"{ClaudeRoot}\proj\{id}\subagents\agent-1.jsonl", subagent);
        return Reader().Discover().Single(g => g.SessionId == id);
    }

    [Fact]
    public void Parse_adds_no_subagent_for_a_transcript_that_starts_inside_the_report_turn()
    {
        var group = WriteWithSubagent(
            [User(0, "work"), Assistant(1, "m1"), User(2, ReportConstants.Prompt), Assistant(3, "m2"), User(6, "more work"), Assistant(7, "m3")],
            [Assistant(4, "s1")]);

        Reader().Parse(group, Now)!.SubagentTotal.ShouldBe(0);
    }

    [Fact]
    public void Parse_adds_a_subagent_for_a_transcript_that_starts_outside_the_report_turn()
    {
        var group = WriteWithSubagent(
            [User(0, "work"), Assistant(1, "m1"), User(2, ReportConstants.Prompt), Assistant(3, "m2"), User(6, "more work"), Assistant(7, "m3")],
            [Assistant(8, "s1")]);

        Reader().Parse(group, Now)!.SubagentTotal.ShouldBe(1);
    }

    [Fact]
    public void Parse_includes_the_report_prompt_row_and_excludes_the_next_human_prompt_row_in_the_window()
    {
        var group = WriteWithSubagent(
            [User(0, "work"), Assistant(1, "m1"), User(2, ReportConstants.Prompt), Assistant(3, "m2"), User(6, "more work"), Assistant(7, "m3")],
            [Assistant(1, "s0", output: 1), Assistant(2, "s1", output: 90), Assistant(6, "s2", output: 5)]);

        var session = Reader().Parse(group, Now)!;

        session.Tokens.Output.ShouldBe(26, "m1, m3, the subagent row before the window (1) and the one at the next human prompt (5); the one at the report prompt row is inside");
    }

    [Fact]
    public void Parse_closes_the_window_at_the_last_known_time_when_the_next_human_prompt_has_no_timestamp()
    {
        var group = WriteWithSubagent(
            [User(0, "work"), Assistant(1, "m1"), User(2, ReportConstants.Prompt), Assistant(3, "m2"), HumanWithoutTimestamp("more work"), Assistant(7, "m3")],
            [Assistant(3, "s1", output: 90), Assistant(8, "s2", output: 5)]);

        var session = Reader().Parse(group, Now)!;

        session.Tokens.Output.ShouldBe(25, "m1, m3 and the subagent row after the window");
    }

    [Fact]
    public void Parse_opens_the_window_after_the_last_known_time_when_the_report_prompt_has_no_timestamp()
    {
        var reportWithoutTimestamp = $$$"""{"type":"user","origin":{"kind":"human"},"message":{"role":"user","content":"{{{ReportConstants.Prompt}}}"}}""";
        var group = WriteWithSubagent(
            [User(0, "work"), Assistant(1, "m1"), reportWithoutTimestamp, Assistant(3, "m2"), User(6, "more work"), Assistant(7, "m3")],
            [Assistant(4, "s1", output: 90)]);

        var session = Reader().Parse(group, Now)!;

        session.Tokens.Output.ShouldBe(20, "m1 and m3; the subagent row inside the window is left out");
    }

    [Fact]
    public void Parse_gives_a_subagent_row_without_a_timestamp_the_time_of_the_row_before_it()
    {
        var group = WriteWithSubagent(
            [User(0, "work"), Assistant(1, "m1"), User(2, ReportConstants.Prompt), Assistant(3, "m2"), User(6, "more work"), Assistant(7, "m3")],
            [Assistant(4, "s1", output: 90), AssistantWithoutTimestamp("s2", 5)]);

        var session = Reader().Parse(group, Now)!;

        session.Tokens.Output.ShouldBe(20);
        session.ApiRequestCount.ShouldBe(2);
    }

    [Fact]
    public void Parse_leaves_subagent_rows_inside_the_report_turn_window_out()
    {
        var id = NewId();
        Write(id, User(0, "work"), Assistant(1, "m1"), User(2, ReportConstants.Prompt), Assistant(3, "m2"), User(6, "more work"), Assistant(7, "m3"));
        WriteLines(fs, $@"{ClaudeRoot}\proj\{id}\subagents\agent-1.jsonl", [Assistant(4, "s1", output: 90), Assistant(8, "s2", output: 5)]);
        var group = Reader().Discover().Single(g => g.SessionId == id);

        var session = Reader().Parse(group, Now)!;

        session.Tokens.Output.ShouldBe(25, "m1, m3 and the subagent row after the report turn");
        session.ApiRequestCount.ShouldBe(3);
    }

    [Fact]
    public void Parse_leaves_subagent_rows_after_a_final_report_prompt_out()
    {
        var id = NewId();
        Write(id, User(0, "work"), Assistant(1, "m1"), User(2, ReportConstants.Prompt), Assistant(3, "m2"));
        WriteLines(fs, $@"{ClaudeRoot}\proj\{id}\subagents\agent-1.jsonl", [Assistant(4, "s1", output: 90)]);
        var group = Reader().Discover().Single(g => g.SessionId == id);

        var session = Reader().Parse(group, Now)!;

        session.Tokens.Output.ShouldBe(10);
        session.ApiRequestCount.ShouldBe(1);
    }

    [Fact]
    public void Parse_counts_replies_again_after_the_next_human_prompt_following_a_report_prompt()
    {
        var group = Write(
            NewId(),
            User(0, "work"),
            Assistant(1, "m1"),
            User(2, ReportConstants.Prompt),
            Assistant(3, "m2", output: 7),
            User(4, "more work"),
            Assistant(5, "m3"));

        var session = Reader().Parse(group, Now)!;

        session.AssistantTurns.ShouldBe(2);
        session.Tokens.Output.ShouldBe(20);
        session.UserTurns.ShouldBe(2);
    }

    [Fact]
    public void Parse_counts_distinct_subagent_messages_apart_from_the_main_agent()
    {
        var id = NewId();
        Write(id, User(0, "hello"), Assistant(1, "m1"), Assistant(2, "m2"));
        WriteLines(
            fs,
            $@"{ClaudeRoot}\proj\{id}\subagents\agent-1.jsonl",
            [
                Assistant(3, "s1"),
                Assistant(4, "s1", output: 30),
                Assistant(5, "s2"),
                """{"type":"assistant","timestamp":"2026-01-10T10:06:00Z","message":{"id":"s9","model":"<synthetic>","usage":{"input_tokens":1,"output_tokens":1},"content":[]}}""",
                """{"type":"assistant","isApiErrorMessage":true,"timestamp":"2026-01-10T10:07:00Z","message":{"id":"s8","model":"claude-x","usage":{"input_tokens":1,"output_tokens":1},"content":[]}}""",
            ]);
        WriteLines(fs, $@"{ClaudeRoot}\proj\{id}\subagents\agent-2.jsonl", [Assistant(8, "s3")]);
        var group = Reader().Discover().Single(g => g.SessionId == id);

        var session = Reader().Parse(group, Now)!;

        session.AssistantTurns.ShouldBe(2);
        session.SubagentAssistantTurns.ShouldBe(3);
        (session.AssistantTurns + session.SubagentAssistantTurns).ShouldBe((int)session.ApiRequestCount);
    }

    [Fact]
    public void Parse_counts_a_subagent_row_outside_the_report_turn_window_but_not_one_inside_it()
    {
        var id = NewId();
        Write(id, User(0, "work"), Assistant(1, "m1"), User(2, ReportConstants.Prompt), Assistant(3, "m2"), User(6, "more work"), Assistant(7, "m3"));
        WriteLines(fs, $@"{ClaudeRoot}\proj\{id}\subagents\agent-1.jsonl", [Assistant(4, "s1"), Assistant(8, "s2")]);
        var group = Reader().Discover().Single(g => g.SessionId == id);

        var session = Reader().Parse(group, Now)!;

        session.AssistantTurns.ShouldBe(2);
        session.SubagentAssistantTurns.ShouldBe(1, "s1 lies inside the report turn window, s2 after it");
        session.ApiRequestCount.ShouldBe(3);
    }

    [Fact]
    public void Parse_does_not_count_a_subagent_row_after_a_final_report_prompt_as_a_subagent_turn()
    {
        var id = NewId();
        Write(id, User(0, "work"), Assistant(1, "m1"), User(2, ReportConstants.Prompt), Assistant(3, "m2"));
        WriteLines(fs, $@"{ClaudeRoot}\proj\{id}\subagents\agent-1.jsonl", [Assistant(4, "s1")]);
        var group = Reader().Discover().Single(g => g.SessionId == id);

        var session = Reader().Parse(group, Now)!;

        session.AssistantTurns.ShouldBe(1);
        session.SubagentAssistantTurns.ShouldBe(0, "the report turn is the last turn, so its window is open-ended");
        session.ApiRequestCount.ShouldBe(1);
    }

    [Fact]
    public void Parse_counts_a_message_id_found_in_both_a_main_and_a_subagent_file_as_a_subagent_turn()
    {
        var id = NewId();
        Write(id, User(0, "hello"), Assistant(1, "m1"), Assistant(2, "shared"));
        WriteLines(fs, $@"{ClaudeRoot}\proj\{id}\subagents\agent-1.jsonl", [Assistant(3, "shared"), Assistant(4, "s1")]);
        var group = Reader().Discover().Single(g => g.SessionId == id);

        var session = Reader().Parse(group, Now)!;

        session.AssistantTurns.ShouldBe(1);
        session.SubagentAssistantTurns.ShouldBe(2);
        session.ApiRequestCount.ShouldBe(3);
    }

    [Fact]
    public void Parse_counts_a_message_id_found_in_both_files_as_a_main_turn_when_the_main_row_has_more_tokens()
    {
        var id = NewId();
        Write(id, User(0, "hello"), Assistant(1, "m1"), Assistant(2, "shared", output: 50));
        WriteLines(fs, $@"{ClaudeRoot}\proj\{id}\subagents\agent-1.jsonl", [Assistant(3, "shared"), Assistant(4, "s1")]);
        var group = Reader().Discover().Single(g => g.SessionId == id);

        var session = Reader().Parse(group, Now)!;

        session.AssistantTurns.ShouldBe(2);
        session.SubagentAssistantTurns.ShouldBe(1);
        session.ApiRequestCount.ShouldBe(3);
    }

    [Fact]
    public void Parse_survives_malformed_lines()
    {
        var id = NewId();
        var group = Write(id, User(0, "hello"), "{broken", """{"type":"assistant","message":{"id":""", Assistant(1, "m1"));

        var session = Reader().Parse(group, Now);

        session.ShouldNotBeNull();
        session.Tokens.Output.ShouldBe(10);
    }

    [Fact]
    public void Parse_UnreadableTranscript_LogsTypeOnly()
    {
        const string sentinel = "sentinel-user-4f2a";
        var id = NewId();
        var path = $@"C:\Users\{sentinel}\.claude\projects\proj\{id}.jsonl";
        WriteLines(fs, path, [User(0, "Review the diff")]);
        fs.GetFile(path).AllowedFileShare = FileShare.None;
        path.ShouldContain(sentinel);
        var logger = new ListLogger<ClaudeSessionReader>();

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
        var path = $@"C:\Users\sentinel-user-4f2a\.claude\projects\proj\{id}.jsonl";
        WriteLines(fs, path, [User(0, "Review the diff")]);
        var logger = new ListLogger<ClaudeSessionReader>();

        Reader(logger).Parse(new SessionFileGroup(id, "", [path]), Now).ShouldNotBeNull();

        logger.Entries.ShouldBeEmpty();
    }
}
