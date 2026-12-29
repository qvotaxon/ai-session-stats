using System;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using SessionInsights.Domain.Reports;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Sessions;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.TestSupport;

namespace SessionInsights.Infrastructure.Tests;

/// <summary>The timeline per prompt that the Claude reader produces (#254). Every row here is invented.</summary>
public sealed class ClaudePromptTimelineTests
{
    private readonly MockFileSystem fs = new();

    private static string At(int? minute) => minute is null ? "" : $"\"timestamp\":\"{Ts(minute.Value)}\",";

    private static string Link(string? uuid, string? parent) =>
        (uuid is null ? "" : $"\"uuid\":\"{uuid}\",") + (parent is null ? "" : $"\"parentUuid\":\"{parent}\",");

    private static string Prompt(int? minute, string? uuid, string? parent = null, string text = "hello", string extra = "") =>
        $$$"""{"type":"user",{{{At(minute)}}}{{{Link(uuid, parent)}}}{{{extra}}}"origin":{"kind":"human"},"message":{"role":"user","content":"{{{text}}}"}}""";

    private static string Request(
        int minute,
        string uuid,
        string? parent,
        string message,
        string usage = "\"input_tokens\":5,\"cache_read_input_tokens\":100,\"cache_creation_input_tokens\":20",
        string extra = "") =>
        $$$"""{"type":"assistant",{{{At(minute)}}}{{{Link(uuid, parent)}}}{{{extra}}}"message":{"id":"{{{message}}}","model":"claude-x","usage":{{{{usage}}},"output_tokens":10},"content":[]}}""";

    private static string TurnDuration(int minute, string uuid, string parent) =>
        $$$"""{"type":"system","subtype":"turn_duration",{{{At(minute)}}}{{{Link(uuid, parent)}}}"durationMs":1000}""";

    private Session Parse(params string[] lines)
    {
        var id = NewId();
        WriteLines(fs, $@"{ClaudeRoot}\proj\{id}.jsonl", lines);
        var reader = new ClaudeSessionReader(fs, Options(), NullLogger<ClaudeSessionReader>.Instance, System.TimeProvider.System, new Application.Snapshots.ContributionIdBuilder());
        var session = reader.Parse(reader.Discover().Single(g => g.SessionId == id), Now)!;

        // A prompt is exactly a counted user turn.
        session.Prompts.Count.ShouldBe(session.UserTurns);
        return session;
    }

    private static DateTimeOffset T(int minute) => DateTimeOffset.Parse(Ts(minute));

    [Fact]
    public void Parse_PlainConversation_GivesIndexTimeAndContext()
    {
        var session = Parse(
            Prompt(0, "p1"),
            Request(1, "a1", "p1", "m1"),
            TurnDuration(2, "s1", "a1"),
            Prompt(5, "p2", "s1"),
            Request(6, "a2", "p2", "m2", "\"input_tokens\":1,\"cache_read_input_tokens\":2,\"cache_creation_input_tokens\":3"));

        session.Prompts.ShouldBe([
            new SessionPrompt("p1", 0, T(0), 125, false, null, false),
            new SessionPrompt("p2", 1, T(5), 6, false, T(2), false)]);
        session.HasSkippedLines.ShouldBeFalse();
    }

    [Fact]
    public void Parse_RequestWrittenBeforeItsParentChain_IsOwnedThroughTheChain()
    {
        var session = Parse(
            Request(2, "a1", "x1", "m1"),
            """{"type":"attachment","uuid":"x1","parentUuid":"p1","attachment":{"type":"other"}}""",
            Prompt(1, "p1"));

        session.Prompts.Single().ContextTokens.ShouldBe(125);
        session.Prompts.Single().ContextFromFallback.ShouldBeFalse();
    }

    [Fact]
    public void Parse_BrokenChain_FallsBackToTheFirstOwnerlessRequestBeforeTheNextPrompt()
    {
        var session = Parse(
            Prompt(0, "p1"),
            Request(1, "a1", "gone", "m1"),
            Prompt(2, "p2"),
            Prompt(3, "p3"));

        session.Prompts.Select(p => (p.ContextTokens, p.ContextFromFallback)).ShouldBe([(125L, true), (null, false), (null, false)]);
    }

    [Fact]
    public void Parse_BrokenChainWrittenOutOfOrder_FallsBackByTime()
    {
        var session = Parse(
            Prompt(0, "p1"),
            Prompt(4, "p2"),
            Request(1, "a1", "gone", "m1"));

        session.Prompts.Select(p => (p.ContextTokens, p.ContextFromFallback)).ShouldBe([(125L, true), (null, false)]);
    }

    [Fact]
    public void Parse_RequestAfterAnInterruptMarker_StillBelongsToThePrompt()
    {
        var session = Parse(
            Prompt(0, "p1"),
            Prompt(1, "i1", "p1", "[Request interrupted by user]"),
            Request(2, "a1", "i1", "m1"),
            Prompt(3, "p2", "a1"));

        session.Prompts.Select(p => p.ContextTokens).ShouldBe([125L, null]);
    }

    [Fact]
    public void Parse_RequestAfterACommand_BelongsToNoPrompt()
    {
        var session = Parse(
            Prompt(0, "p1"),
            Prompt(1, "c1", "p1", "<command-name>/clear</command-name>"),
            Request(2, "a1", "c1", "m1"),
            Prompt(3, "p2", "a1"));

        session.Prompts.Select(p => p.ContextTokens).ShouldBe([null, null]);
    }

    [Fact]
    public void Parse_RequestAfterAnInterruptAndACommand_BelongsToNoPrompt()
    {
        var session = Parse(
            Prompt(0, "p1"),
            Prompt(1, "i1", "p1", "[Request interrupted by user]"),
            Prompt(2, "c1", "i1", "<command-name>/clear</command-name>"),
            Request(3, "a1", "c1", "m1"));

        session.Prompts.Single().ContextTokens.ShouldBeNull();
    }

    [Fact]
    public void Parse_ReportTurnBetweenPrompts_HasNoContextFromItAndNoPrecedingTurnEnd()
    {
        var session = Parse(
            Prompt(0, "p1"),
            TurnDuration(1, "s1", "p1"),
            Prompt(2, "r1", "s1", ReportConstants.Prompt),
            Request(3, "a1", "r1", "m1"),
            Prompt(4, "p2", "a1"));

        session.Prompts[0].ContextTokens.ShouldBeNull();
        session.Prompts[1].PrecedingTurnEndedAt.ShouldBeNull();
    }

    [Fact]
    public void Parse_SidechainRequest_IsIgnored()
    {
        var session = Parse(
            Prompt(0, "p1"),
            Request(1, "a1", "p1", "m1", "\"input_tokens\":9,\"cache_read_input_tokens\":9,\"cache_creation_input_tokens\":9", "\"isSidechain\":true,"),
            Request(2, "a2", "a1", "m2"),
            TurnDuration(3, "s1", "a2"),
            Request(4, "a3", "s1", "m3", extra: "\"isSidechain\":true,"),
            Prompt(5, "p2", "s1"));

        session.Prompts[0].ContextTokens.ShouldBe(125);
        session.Prompts[1].PrecedingTurnEndedAt.ShouldBe(T(3));
    }

    [Fact]
    public void Parse_MessageOfSeveralRows_IsTakenOnce()
    {
        var session = Parse(Prompt(0, "p1"), Request(1, "a1", "p1", "m1"), Request(2, "a2", "a1", "m1"));

        session.Prompts.Single().ContextTokens.ShouldBe(125);
    }

    [Theory]
    [InlineData("\"cache_read_input_tokens\":1,\"cache_creation_input_tokens\":1")]
    [InlineData("\"input_tokens\":1,\"cache_creation_input_tokens\":1")]
    [InlineData("\"input_tokens\":1,\"cache_read_input_tokens\":1")]
    [InlineData("\"input_tokens\":0,\"cache_read_input_tokens\":0,\"cache_creation_input_tokens\":0")]
    public void Parse_UsageWithAMissingPartOrNothing_HasNoContext(string usage)
    {
        var session = Parse(Prompt(0, "p1"), Request(1, "a1", "p1", "m1", usage));

        session.Prompts.Single().ContextTokens.ShouldBeNull();
    }

    [Fact]
    public void Parse_ParentCycle_Ends()
    {
        var session = Parse(Prompt(0, "p1"), Request(1, "a1", "a2", "m1"), Request(2, "a2", "a1", "m2"));

        session.Prompts.Single().ContextTokens.ShouldBe(125);
        session.Prompts.Single().ContextFromFallback.ShouldBeTrue();
    }

    [Fact]
    public void Parse_QueuedPrompt_IsMarkedAsSentWhileWorking()
    {
        var session = Parse(Prompt(0, "p1"), Prompt(1, "p2", extra: "\"promptSource\":\"queued\","));

        session.Prompts.Select(p => p.SentWhileWorking).ShouldBe([false, true]);
    }

    [Fact]
    public void Parse_PromptWithoutUuidOrTime_KeepsItsPlaceAndHasNoIdOrTime()
    {
        var session = Parse(
            Prompt(0, "p1"),
            Request(1, "a1", "p1", "m1"),
            Prompt(null, null),
            Prompt(5, "p3"));

        session.Prompts.Select(p => (p.Id, p.Index, p.At)).ShouldBe([("p1", 0, T(0)), (null, 1, null), ("p3", 2, T(5))]);
        session.Prompts[1].PrecedingTurnEndedAt.ShouldBeNull();
        session.Prompts[2].PrecedingTurnEndedAt.ShouldBeNull();
    }

    [Fact]
    public void Parse_PromptsOutOfFileOrder_AreIndexedByTime()
    {
        var session = Parse(Prompt(5, "p2"), Prompt(0, "p1"));

        session.Prompts.Select(p => p.Id).ShouldBe(["p1", "p2"]);
    }

    [Fact]
    public void Parse_RepeatedPromptUuid_KeepsBothPrompts()
    {
        var session = Parse(Prompt(0, "p1"), Request(1, "a1", "p1", "m1"), Prompt(2, "p1"));

        session.Prompts.Select(p => p.ContextTokens).ShouldBe([125L, null]);
    }

    [Fact]
    public void Parse_TwoPromptsWithoutAnAgentTurn_HaveNoPrecedingTurnEnd()
    {
        var session = Parse(Prompt(0, "p1"), Request(1, "a1", "p1", "m1"), Prompt(2, "p2", "a1"), Prompt(3, "p3", "p2"));

        session.Prompts.Select(p => p.PrecedingTurnEndedAt).ShouldBe([null, T(1), null]);
    }

    [Fact]
    public void Parse_InterruptMarker_EndsTheTurn()
    {
        var session = Parse(
            Prompt(0, "p1"),
            Request(1, "a1", "p1", "m1"),
            Prompt(3, "i1", "a1", "[Request interrupted by user]"),
            Prompt(5, "p2", "i1"));

        session.Prompts[1].PrecedingTurnEndedAt.ShouldBe(T(3));
    }

    [Fact]
    public void Parse_MalformedLine_SetsHasSkippedLines()
    {
        var session = Parse(Prompt(0, "p1"), "{\"type\":\"user\",broken");

        session.HasSkippedLines.ShouldBeTrue();
    }

    // Permission waits per prompt (#869).

    private const string Cli = "\"entrypoint\":\"cli\",\"promptSource\":\"typed\",";
    private const string Command = "<command-name>/clear</command-name>";
    private const string Shell = "<bash-input>ls</bash-input>";

    private static string Typed(int minute, string uuid, string text = "hello", string extra = Cli) => Prompt(minute, uuid, text: text, extra: extra);

    private static string Call(int? minute, string id, string tool = "Bash") =>
        $$$"""{"type":"assistant",{{{At(minute)}}}"message":{"id":"m-{{{id}}}","model":"claude-x","content":[{"type":"tool_use","id":"{{{id}}}","name":"{{{tool}}}","input":{}}]}}""";

    private static string Result(int minute, string id, string? source = null, string extra = "", bool error = false)
    {
        var decision = source is null ? "" : $"\"permissionDecision\":{{\"decision\":\"accept\",\"source\":\"{source}\"}},";
        var failed = error ? ",\"is_error\":true" : "";
        return $$$"""{"type":"user",{{{At(minute)}}}{{{decision}}}{{{extra}}}"message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"{{{id}}}","content":"x"{{{failed}}}}]}}""";
    }

    private static string Denied(int minute, string id, string kind = "user-rejected", bool beforeRun = true, bool byPerson = true) =>
        Result(
            minute,
            id,
            extra: $"\"toolDenialKind\":\"{kind}\"," + (beforeRun ? "\"toolDenialBeforeRun\":true," : "") + (byPerson ? "\"toolDenialByPerson\":true," : ""),
            error: true);

    private static int?[] Waits(Session session) => [.. session.Prompts.Select(p => p.PermissionWaits)];

    private Session ParseWithSubagent(string[] subagent, params string[] lines)
    {
        var id = NewId();
        WriteLines(fs, $@"{ClaudeRoot}\proj\{id}.jsonl", lines);
        WriteLines(fs, $@"{ClaudeRoot}\proj\{id}\subagents\agent-a.jsonl", subagent);
        var reader = new ClaudeSessionReader(fs, Options(), NullLogger<ClaudeSessionReader>.Instance, System.TimeProvider.System, new Application.Snapshots.ContributionIdBuilder());
        return reader.Parse(reader.Discover().Single(g => g.SessionId == id), Now)!;
    }

    [Fact]
    public void Parse_AnsweredRequests_AreCountedPerPrompt()
    {
        var session = Parse(
            Typed(0, "p1"),
            Call(1, "t1"),
            Result(2, "t1", "user_temporary"),
            Call(3, "t2"),
            Result(4, "t2", "user_temporary"),
            Typed(5, "p2"),
            Call(6, "t3"),
            Result(7, "t3", "config"));

        Waits(session).ShouldBe([2, 0]);
    }

    [Theory]
    [InlineData("user_temporary", 1)]
    [InlineData("user_permanent", 1)]
    [InlineData("user_reject", 1)]
    [InlineData("config", 0)]
    [InlineData("hook", 0)]
    [InlineData("invalid_input", 0)]
    [InlineData("user_abort", 0)]
    public void Parse_DecisionSource_DecidesWhetherItIsAWait(string source, int expected)
    {
        var session = Parse(Typed(0, "p1"), Call(1, "t1"), Result(2, "t1", source));

        Waits(session).ShouldBe([expected]);
    }

    [Fact]
    public void Parse_UnknownDecisionSource_LeavesThatPromptWithoutACount()
    {
        var session = Parse(Typed(0, "p1"), Call(1, "t1"), Result(2, "t1", "something_new"), Typed(3, "p2"));

        Waits(session).ShouldBe([null, 0]);
    }

    [Fact]
    public void Parse_RefusedOrDismissedQuestion_IsAWaitAndShowsThatTheSessionWritesEvents()
    {
        var session = Parse(Typed(0, "p1"), Call(1, "t1"), Denied(2, "t1"), Typed(3, "p2"));

        Waits(session).ShouldBe([1, 0]);
    }

    [Theory]
    [InlineData("user-rejected", false, false)]
    [InlineData("user-rejected", true, false)]
    [InlineData("user-rejected", false, true)]
    [InlineData("interrupted", false, false)]
    [InlineData("something-new", true, true)]
    public void Parse_OtherDenialWithoutASource_LeavesThatPromptWithoutACount(string kind, bool beforeRun, bool byPerson)
    {
        var session = Parse(
            Typed(0, "p1"),
            Call(1, "t1"),
            Denied(2, "t1", kind, beforeRun, byPerson),
            Typed(3, "p2"),
            Call(4, "t2"),
            Result(5, "t2", "config"));

        Waits(session).ShouldBe([null, 0]);
    }

    [Fact]
    public void Parse_ErrorResultWithoutSourceOrDenialKind_IsNoWait()
    {
        var session = Parse(Typed(0, "p1"), Call(1, "t1"), Result(2, "t1", error: true), Call(3, "t2"), Result(4, "t2", "config"));

        Waits(session).ShouldBe([0]);
    }

    [Fact]
    public void Parse_SucceededResultWithoutSourceOrDenialKind_LeavesThatPromptWithoutACount()
    {
        var session = Parse(Typed(0, "p1"), Call(1, "t1"), Result(2, "t1"), Typed(3, "p2"), Call(4, "t2"), Result(5, "t2", "config"));

        Waits(session).ShouldBe([null, 0]);
    }

    [Theory]
    [InlineData("AskUserQuestion")]
    [InlineData("ExitPlanMode")]
    public void Parse_ResultOfAQuestionOrAPlan_IsNeverAWait(string tool)
    {
        var session = Parse(
            Typed(0, "p1"),
            Call(1, "t1", tool),
            Result(2, "t1", "user_temporary"),
            Call(3, "t2", tool),
            Result(4, "t2", "user_reject"),
            Call(5, "t3", tool),
            Denied(6, "t3"),
            Call(7, "t4"),
            Result(8, "t4", "config"));

        Waits(session).ShouldBe([0]);
    }

    [Theory]
    [InlineData("Bash", 1)]
    [InlineData("AskUserQuestion", 0)]
    public void Parse_ResultReadBeforeItsCall_IsLookedUpAfterwards(string tool, int expected)
    {
        var session = Parse(Typed(0, "p1"), Result(2, "t1", "user_temporary"), Call(1, "t1", tool));

        Waits(session).ShouldBe([expected]);
    }

    [Fact]
    public void Parse_WaitWithoutACallInAnyFile_LeavesThatPromptWithoutACount()
    {
        var session = Parse(
            Typed(0, "p1"),
            Call(1, "t1"),
            Result(2, "t1", "user_temporary"),
            Result(3, "gone", "user_temporary"),
            Typed(4, "p2"));

        Waits(session).ShouldBe([null, 0]);
    }

    [Fact]
    public void Parse_NoWaitWithoutACallInAnyFile_ChangesNothing()
    {
        var session = Parse(Typed(0, "p1"), Result(1, "gone", "config"));

        Waits(session).ShouldBe([0]);
    }

    [Fact]
    public void Parse_SessionWithoutPermissionEvents_HasNoCount()
    {
        Waits(Parse(Typed(0, "p1"), Typed(3, "p2"))).ShouldBe([null, null]);
        Waits(Parse(Typed(0, "p1"), Call(1, "t1"), Result(2, "t1"), Typed(3, "p2"))).ShouldBe([null, null]);
    }

    [Fact]
    public void Parse_DecisionSourceOnlyInAReportTurn_GivesNoCountAtAll()
    {
        var session = Parse(
            Typed(0, "p1"),
            Typed(1, "r1", ReportConstants.Prompt),
            Call(2, "t1"),
            Result(3, "t1", "user_temporary"),
            Typed(4, "p2"));

        Waits(session).ShouldBe([null, null]);
    }

    [Fact]
    public void Parse_WaitOfTheReportTurn_IsNotCounted()
    {
        var session = Parse(
            Typed(0, "p1"),
            Call(1, "t1"),
            Result(2, "t1", "config"),
            Typed(3, "r1", ReportConstants.Prompt),
            Call(4, "t2"),
            Result(5, "t2", "user_temporary"),
            Typed(6, "p2"));

        Waits(session).ShouldBe([0, 0]);
    }

    [Fact]
    public void Parse_SameResultInTwoRowsAndTwoFiles_IsCountedOnce()
    {
        var session = ParseWithSubagent(
            [Result(2, "t1", "user_temporary")],
            Typed(0, "p1"),
            Call(1, "t1"),
            Result(2, "t1", "user_temporary"),
            Result(3, "t1", "user_temporary"));

        Waits(session).ShouldBe([1]);
    }

    [Fact]
    public void Parse_SubagentWait_BelongsToThePromptRunningAtItsTime()
    {
        var session = ParseWithSubagent(
            [Call(1, "t1"), Result(2, "t1", "user_temporary"), Call(5, "t2"), Result(6, "t2", "user_temporary")],
            Typed(0, "p1"),
            Typed(4, "p2"));

        Waits(session).ShouldBe([1, 1]);
    }

    [Fact]
    public void Parse_WaitBeforeTheFirstPrompt_BelongsToNoPrompt()
    {
        var session = Parse(Call(0, "t1"), Result(1, "t1", "user_temporary"), Typed(2, "p1"));

        Waits(session).ShouldBe([0]);
    }

    [Fact]
    public void Parse_WaitAfterAQueuedPrompt_BelongsToTheQueuedPrompt()
    {
        var session = Parse(
            Typed(0, "p1"),
            Call(1, "t1"),
            Typed(2, "p2", extra: "\"entrypoint\":\"cli\",\"promptSource\":\"queued\","),
            Result(3, "t1", "user_temporary"));

        Waits(session).ShouldBe([0, 1]);
    }

    [Theory]
    [InlineData(Command)]
    [InlineData(Shell)]
    public void Parse_WaitAfterACommandOnACallMadeAfterIt_LeavesThePromptBeforeWithoutACount(string command)
    {
        var session = Parse(
            Typed(0, "p1"),
            Call(1, "t1"),
            Result(2, "t1", "user_temporary"),
            Typed(3, "c1", command),
            Call(4, "t2"),
            Result(5, "t2", "user_temporary"),
            Typed(6, "p2"),
            Call(7, "t3"),
            Result(8, "t3", "user_temporary"));

        Waits(session).ShouldBe([null, 1]);
    }

    [Theory]
    [InlineData(Command)]
    [InlineData(Shell)]
    [InlineData(ReportConstants.Prompt)]
    public void Parse_WaitAfterACutOnACallMadeInThePromptsPart_IsCounted(string cut)
    {
        var session = Parse(Typed(0, "p1"), Call(1, "t1"), Typed(2, "c1", cut), Result(3, "t1", "user_temporary"));

        Waits(session).ShouldBe([1]);
    }

    [Theory]
    [InlineData(Command, null)]
    [InlineData(Command, 0)]
    [InlineData(ReportConstants.Prompt, null)]
    [InlineData(ReportConstants.Prompt, 0)]
    public void Parse_WaitAfterACutOnACallNotCertainlyOfThatPart_LeavesThePromptWithoutACount(string cut, int? callMinute)
    {
        var session = Parse(Call(callMinute, "t1"), Typed(1, "p1"), Typed(2, "c1", cut), Result(3, "t1", "user_temporary"));

        Waits(session).ShouldBe([null]);
    }

    [Theory]
    [InlineData(Command)]
    [InlineData(ReportConstants.Prompt)]
    public void Parse_CutWithoutAWaitAfterIt_KeepsTheCount(string cut)
    {
        var session = Parse(Typed(0, "p1"), Call(1, "t1"), Result(2, "t1", "user_temporary"), Typed(3, "c1", cut));

        Waits(session).ShouldBe([1]);
    }

    [Fact]
    public void Parse_WaitOfTheMainAgentOnACallOfTheReportTurn_KeepsTheCount()
    {
        var session = Parse(
            Typed(0, "p1"),
            Call(1, "t1"),
            Result(2, "t1", "user_temporary"),
            Typed(3, "r1", ReportConstants.Prompt),
            Call(4, "t2"),
            Result(5, "t2", "user_temporary"));

        Waits(session).ShouldBe([1]);
    }

    [Fact]
    public void Parse_SubagentWaitDuringAReportTurn_LeavesThePromptBeforeWithoutACount()
    {
        var session = ParseWithSubagent(
            [Call(4, "t2"), Result(5, "t2", "user_temporary")],
            Typed(0, "p1"),
            Call(1, "t1"),
            Result(2, "t1", "config"),
            Typed(3, "r1", ReportConstants.Prompt));

        Waits(session).ShouldBe([null]);
    }

    [Fact]
    public void Parse_RowsOutOfFileOrder_AreCountedByTime()
    {
        var session = Parse(Typed(5, "p2"), Typed(0, "p1"), Call(1, "t1"), Result(2, "t1", "user_temporary"));

        Waits(session).ShouldBe([1, 0]);
    }

    [Theory]
    [InlineData("sdk", "claude-desktop", 1)]
    [InlineData("queued", "claude-desktop", 1)]
    [InlineData("typed", "cli", 1)]
    [InlineData("queued", "cli", 1)]
    [InlineData("sdk", "cli", null)]
    [InlineData("sdk", "sdk-cli", null)]
    [InlineData("queued", "sdk-cli", null)]
    [InlineData("typed", "something-new", null)]
    [InlineData("typed", null, null)]
    [InlineData(null, "cli", null)]
    public void Parse_OnlyPromptsTypedInTheTerminalOrTheDesktopApp_HaveACount(string? promptSource, string? entrypoint, int? expected)
    {
        var extra = (promptSource is null ? "" : $"\"promptSource\":\"{promptSource}\",") + (entrypoint is null ? "" : $"\"entrypoint\":\"{entrypoint}\",");

        var session = Parse(Typed(0, "p1", extra: extra), Call(1, "t1"), Result(2, "t1", "user_temporary"));

        Waits(session).ShouldBe([expected]);
    }
}
