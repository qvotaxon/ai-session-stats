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
}
