using System;
using System.Collections.Generic;
using System.Linq;
using SessionInsights.Domain.Sessions;
using Shouldly;
using Xunit;
using static SessionInsights.Domain.Sessions.ActivityKind;

namespace SessionInsights.Application.Tests;

/// <summary>"Where a session's time went" (#256). Times are in minutes from an invented start.</summary>
public sealed class SessionTimeTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 10, 10, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset M(double minute) => Start.AddMinutes(minute);

    private static ActivityEvent E(double minute, ActivityKind kind, string? id = null, CallKind call = CallKind.Tool) => new(M(minute), kind, id, call);

    private static long Ms(double minutes) => (long)(minutes * 60_000);

    private static SessionPrompt Answered(int index, double at, double ended) => new(null, index, M(at), null, false, M(ended), false);

    private static SessionTiming Calculate(IReadOnlyList<ActivityEvent> main, IReadOnlyList<SessionPrompt>? prompts = null, params SubagentActivity[] subagents) =>
        SessionTimeCalculator.Calculate(main, subagents, prompts ?? [], null);

    private static AgentTime Time(double working = 0, double waiting = 0, double user = 0, double other = 0) =>
        new(Ms(working), null, Ms(waiting), Ms(user), Ms(other));

    public static TheoryData<string, ActivityEvent[], double?[]> Prompted() => new()
    {
        { "one turn", [E(0, Prompt), E(2, Work), E(2, TurnEnd)], [2] },
        { "a subagent call", [E(0, Prompt), E(0, CallStart, "a", CallKind.Subagent), E(5, CallEnd, "a", CallKind.Subagent), E(6, Work), E(6, TurnEnd)], [6] },
        { "an answered question", [E(0, Prompt), E(2, CallStart, "q", CallKind.Question), E(62, CallEnd, "q", CallKind.Question), E(65, Work), E(65, TurnEnd)], [5] },
        { "a question next to another call", [E(0, Prompt), E(0, CallStart, "q", CallKind.Question), E(0, CallStart, "t"), E(4, CallEnd, "t"), E(10, CallEnd, "q", CallKind.Question), E(11, Work), E(11, TurnEnd)], [5] },
        { "steps that each end a turn", [E(0, Prompt), E(1, Work), E(1, TurnEnd), E(1.5, Work), E(3, Work), E(3, TurnEnd)], [2.5] },
        { "a background task starts the agent again", [E(0, Prompt), E(5, Work), E(5, TurnEnd), E(45, Work), E(47, Work), E(47, TurnEnd)], [7] },
        { "a command after the end of the turn", [E(0, Prompt), E(2, Work), E(2, TurnEnd), E(3, Command), E(4, Work), E(9, Work), E(20, Prompt), E(21, Work), E(21, TurnEnd)], [2, 1] },
        { "a reply", [E(0, Prompt), E(1, Work), E(1, TurnEnd), E(30, Prompt), E(32, Work), E(32, TurnEnd)], [1, 2] },
        { "an interrupt", [E(0, Prompt), E(0, CallStart, "t"), E(3, Work), E(3, Abort), E(10, Prompt), E(11, Work), E(11, TurnEnd)], [3, 1] },
        { "a prompt sent while working", [E(0, Prompt), E(0, CallStart, "t"), E(2, QueuedPrompt), E(3, CallEnd, "t"), E(4, Work), E(4, TurnEnd)], [2, 2] },
        { "two prompts with nothing between", [E(0, Prompt), E(1, Prompt), E(2, Work), E(2, TurnEnd)], [null, 1] },
        { "the last turn still runs", [E(0, Prompt), E(2, Work)], [null] },
        { "a question is still open", [E(0, Prompt), E(1, CallStart, "q", CallKind.Question)], [null] },
        { "a report turn after the last turn", [E(0, Prompt), E(1, Work), E(1, TurnEnd), E(3, Left), E(30, Left)], [1] },
        { "a killed CLI", [E(0, Prompt), E(1, Work), E(1, TurnEnd), E(2, CallStart, "t"), E(1440, Prompt), E(1441, Work), E(1441, TurnEnd)], [null, 1] },
        { "a command typed while the turn runs", [E(0, Prompt), E(1, Work), E(2, Command), E(3, Work), E(3, TurnEnd)], [null] },
    };

    [Theory]
    [MemberData(nameof(Prompted))]
    public void Calculate_EachPrompt_AddsUpTheTimeItsTurnWasRunning(string name, ActivityEvent[] events, double?[] minutes) =>
        Calculate(events).AgentWorkingMs.ToArray().ShouldBe(minutes.Select(m => m is { } v ? Ms(v) : (long?)null).ToArray(), name);

    [Fact]
    public void Calculate_ACommand_ChangesNoOtherSum()
    {
        var main = new[] { E(0, Prompt), E(2, Work), E(2, TurnEnd), E(4, Work), E(10, Prompt), E(11, Work) };

        // The second command is the last event and more than the activity gap from any row.
        var with = Calculate([.. main, E(3, Command), E(30, Command)]);

        with.Main.ShouldBe(Calculate(main).Main);
        with.Windows.ShouldBe(Calculate(main).Windows);
        with.Live.ShouldBe(Calculate(main).Live);
    }

    public static TheoryData<string, ActivityEvent[], AgentTime> Lines() => new()
    {
        { "the model is answering", [E(0, Prompt), E(2, Work)], Time(working: 2) },
        { "a tool call is open", [E(0, Prompt), E(0, CallStart, "t"), E(3, CallEnd, "t")], Time(working: 3) },
        { "a gap to a prompt without a reply time", [E(0, Prompt), E(1, Work), E(1, TurnEnd), E(9, Prompt)], Time(working: 1, other: 8) },
        { "only a question is open", [E(0, Prompt), E(0, CallStart, "q", CallKind.Question), E(4, CallEnd, "q", CallKind.Question)], Time(user: 4) },
        { "a question next to another call", [E(0, Prompt), E(0, CallStart, "q", CallKind.Question), E(0, CallStart, "t"), E(4, CallEnd, "t")], Time(working: 4) },
        { "only subagent calls are open", [E(0, Prompt), E(0, CallStart, "a", CallKind.Subagent), E(5, CallEnd, "a", CallKind.Subagent)], Time(waiting: 5) },
        { "a subagent call next to another call", [E(0, Prompt), E(0, CallStart, "a", CallKind.Subagent), E(0, CallStart, "t"), E(5, CallEnd, "t")], Time(working: 5) },
        { "the turn had ended and nothing runs", [E(0, Prompt), E(1, Work), E(1, TurnEnd), E(4, Work)], Time(working: 1, other: 3) },
        { "an abort closes the open call", [E(0, Prompt), E(0, CallStart, "t"), E(1, Work), E(1, Abort), E(6, Work)], Time(working: 1, other: 5) },
        { "a prompt closes a call of a killed CLI", [E(0, Prompt), E(0, CallStart, "t"), E(5, Prompt), E(6, Work)], Time(working: 1, other: 5) },
        { "a queued prompt leaves the call open", [E(0, Prompt), E(0, CallStart, "t"), E(2, QueuedPrompt), E(3, CallEnd, "t")], Time(working: 3) },
        { "rows before the first prompt are not counted", [E(0, Work), E(5, Prompt), E(6, Work)], Time(working: 1) },
    };

    [Theory]
    [MemberData(nameof(Lines))]
    public void Calculate_MainAgent_TakesTheFirstLineThatFits(string name, ActivityEvent[] events, AgentTime expected) =>
        Calculate(events).Main.ShouldBe(expected, name);

    [Fact]
    public void Calculate_AfterTheTurn_WaitsOnASubagentUpToItsLastRow()
    {
        var main = new[] { E(0, Prompt), E(1, Work), E(1, TurnEnd), E(20, Work) };
        var subagent = new SubagentActivity("explore", [E(1, Work), E(2, CallStart, "t"), E(12, CallEnd, "t"), E(13, Work)]);

        var timing = Calculate(main, subagents: subagent);

        timing.Main.ShouldBe(Time(working: 1, waiting: 12, other: 7));
        timing.Subagents.ShouldBe([new SubagentTime("explore", new AgentTime(Ms(12), null, 0, null, 0))]);
    }

    [Fact]
    public void Calculate_UsersTurn_IsTheReplyTimesPlusQuestionTime_AndTheFiveAddUpToTheSpan()
    {
        // Out of order on purpose; a queued prompt adds no user's turn.
        var main = new[]
        {
            E(10, Prompt), E(0, Prompt), E(1, CallStart, "q", CallKind.Question), E(3, CallEnd, "q", CallKind.Question),
            E(6, Work), E(6, TurnEnd), E(11, QueuedPrompt), E(12, Work),
        };

        var time = Calculate(main, [new SessionPrompt(null, 0, M(0), null, false, null, false), Answered(1, 10, 6)]).Main;

        time.UserTurnMs.ShouldBe(Ms(2 + 4));
        (time.WorkingMs + time.WaitingOnSubagentsMs + time.UserTurnMs + time.OtherMs).ShouldBe(Ms(12));
    }

    [Fact]
    public void Calculate_AReportTurnInTheMiddle_IsInNoPart()
    {
        var main = new[] { E(0, Prompt), E(1, Work), E(1, TurnEnd), E(3, Left), E(30, Left), E(40, Prompt), E(41, Work) };

        var time = Calculate(main).Main;

        time.ShouldBe(Time(working: 2));
    }

    [Theory]
    [InlineData(5.0, 1)]
    [InlineData(5.0001, 2)]
    public void Calculate_Windows_SplitAfterMoreThanFiveMinutes(double second, int windows) =>
        Calculate([E(0, Prompt), E(second, Work)]).Windows.Count.ShouldBe(windows);

    [Fact]
    public void Calculate_Windows_AreTakenOverAllAgentsTogether()
    {
        var timing = Calculate([E(0, Prompt), E(12, Work)], subagents: new SubagentActivity(null, [E(4, Work), E(8, Work)]));

        timing.Windows.ShouldBe([new ActivityWindow(M(0), M(12))]);
    }

    [Theory]
    [InlineData(Abort, LiveState.UserTurn)]
    [InlineData(Prompt, LiveState.UserTurn)]
    [InlineData(QueuedPrompt, LiveState.Working)]
    public void Calculate_ASubagentCallWithoutAResult_IsNotOpenAfterAStop(ActivityKind kind, LiveState expected)
    {
        var main = new[] { E(0, Prompt), E(0, CallStart, "a", CallKind.Subagent), E(2, kind), E(3, Work), E(3, TurnEnd) };

        var live = Calculate(main, subagents: new SubagentActivity(null, [E(1, Work), E(1, CallStart, "t")])).Live;

        LiveStates.Of(live, M(20)).ShouldBe(expected);
    }

    [Fact]
    public void Calculate_ASubagentCallStartedAfterTheLastStop_IsOpen()
    {
        var main = new[] { E(0, Prompt), E(2, Work), E(2, TurnEnd) };

        Calculate(main, subagents: new SubagentActivity(null, [E(3, CallStart, "t")])).Live.SubagentCallOpen.ShouldBeTrue();
    }

    [Fact]
    public void Calculate_NoRowWithATime_GivesNoValue()
    {
        var timing = Calculate([]);

        timing.Main.ShouldBe(AgentTime.NotAvailable);
        timing.Windows.ShouldBeEmpty();
    }
}
