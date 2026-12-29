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

/// <summary>The timeline per prompt that the Copilot reader produces (#254). Every event here is invented.</summary>
public sealed class CopilotPromptTimelineTests
{
    private readonly MockFileSystem fs = new();

    private static string Event(string type, int minute, string data = "{}", string? id = null, string? agentId = null) =>
        $$"""{"type":"{{type}}",{{(agentId is null ? "" : $"\"agentId\":\"{agentId}\",")}}{{(id is null ? "" : $"\"id\":\"{id}\",")}}"timestamp":"{{Ts(minute)}}","data":{{data}}}""";

    private static string User(int minute, string id, string text = "hello", string extra = "") =>
        Event("user.message", minute, $$"""{"content":"{{text}}"{{extra}}}""", id);

    private static string Usage(int minute, string inputTokens = "\"inputTokens\":100,", string extra = "", string? agentId = null) =>
        Event("session.usage_record", minute, $$$"""{"usage":{{{{inputTokens}}}"cacheReadTokens":40,"model":"gpt-x"}{{{extra}}}}""", agentId: agentId);

    private Session Parse(params string[] lines)
    {
        var id = NewId();
        WriteLines(fs, $@"{CopilotRoot}\{id}\events.jsonl", lines);
        var reader = new CopilotSessionReader(fs, Options(), NullLogger<CopilotSessionReader>.Instance, TimeProvider.System, new Application.Snapshots.ContributionIdBuilder());
        var session = reader.Parse(reader.Discover().Single(g => g.SessionId == id), Now)!;

        session.Prompts.Count.ShouldBe(session.UserTurns);
        return session;
    }

    private static DateTimeOffset T(int minute) => DateTimeOffset.Parse(Ts(minute));

    [Fact]
    public void Parse_PlainConversation_GivesIndexTimeRawInputTokensAndTurnEnd()
    {
        var session = Parse(
            User(0, "u1"),
            Usage(1),
            Usage(2, "\"inputTokens\":500,"),
            Event("assistant.turn_end", 3),
            User(5, "u2"),
            Usage(6, "\"inputTokens\":200,"));

        session.Prompts.ShouldBe([
            new SessionPrompt("u1", 0, T(0), 100, false, null, false),
            new SessionPrompt("u2", 1, T(5), 200, false, T(3), false)]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\"inputTokens\":0,")]
    public void Parse_UsageWithoutInputTokens_HasNoContext(string inputTokens)
    {
        var session = Parse(User(0, "u1"), Usage(1, inputTokens), Usage(2));

        session.Prompts.Single().ContextTokens.ShouldBeNull();
    }

    [Fact]
    public void Parse_NoUsageRecordBeforeTheNextPrompt_HasNoContext()
    {
        var session = Parse(User(0, "u1"), User(1, "u2"), Usage(2));

        session.Prompts.Select(p => p.ContextTokens).ShouldBe([null, 100L]);
    }

    [Fact]
    public void Parse_SubagentRecordsAndTurnEnds_AreIgnored()
    {
        var session = Parse(
            User(0, "u1"),
            Usage(1, "\"inputTokens\":7,", agentId: "sub"),
            Usage(2, "\"inputTokens\":8,", ",\"parentToolCallId\":\"c1\""),
            Usage(3),
            Event("assistant.turn_end", 4),
            Event("assistant.turn_end", 5, agentId: "sub"),
            User(6, "u2"));

        session.Prompts[0].ContextTokens.ShouldBe(100);
        session.Prompts[1].PrecedingTurnEndedAt.ShouldBe(T(4));
    }

    [Theory]
    [InlineData("steering", true)]
    [InlineData("queued", true)]
    [InlineData("immediate", false)]
    public void Parse_Delivery_MarksAPromptSentWhileWorking(string delivery, bool expected)
    {
        var session = Parse(User(0, "u1", extra: $",\"delivery\":\"{delivery}\""));

        session.Prompts.Single().SentWhileWorking.ShouldBe(expected);
    }

    [Fact]
    public void Parse_UserAbort_EndsTheTurn()
    {
        var session = Parse(User(0, "u1"), Event("abort", 2, "{\"reason\":\"user_initiated\"}"), User(3, "u2"));

        session.Prompts[1].PrecedingTurnEndedAt.ShouldBe(T(2));
    }

    [Fact]
    public void Parse_ReportWindow_AddsNothingAndClearsThePrecedingTurnEnd()
    {
        var session = Parse(
            User(0, "u1"),
            Event("assistant.turn_end", 1),
            User(2, "r1", ReportConstants.Prompt),
            Usage(3),
            Event("assistant.turn_end", 4),
            User(5, "u2"));

        session.Prompts.Select(p => p.Id).ShouldBe(["u1", "u2"]);
        session.Prompts[0].ContextTokens.ShouldBeNull();
        session.Prompts[1].PrecedingTurnEndedAt.ShouldBeNull();
    }

    [Fact]
    public void Parse_TurnEnd_ChangesNoActivityDurationOrTimeline()
    {
        var id = new[] { User(0, "u1"), Usage(1) };

        var without = Parse(id);
        var with = Parse([.. id, Event("assistant.turn_end", 59)]);

        with.LastActivityAt.ShouldBe(without.LastActivityAt);
        with.EndedAt.ShouldBe(without.EndedAt);
        with.DurationSeconds.ShouldBe(without.DurationSeconds);
        with.Timeline.ShouldBe(without.Timeline);
    }

    [Fact]
    public void Parse_MalformedLine_SetsHasSkippedLines()
    {
        var session = Parse(User(0, "u1"), "{broken");

        session.HasSkippedLines.ShouldBeTrue();
    }
}
