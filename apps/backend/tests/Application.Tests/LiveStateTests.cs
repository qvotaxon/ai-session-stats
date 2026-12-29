using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Application.Sessions;
using SessionInsights.Domain.Sessions;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests;

/// <summary>The live state of a session (#256), judged with a fixed clock.</summary>
public sealed class LiveStateTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 10, 12, 0, 0, TimeSpan.Zero);

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Time { get; set; } = Now;

        public override DateTimeOffset GetUtcNow() => Time;
    }

    private static LiveSignal Signal(int ago, bool question = false, bool working = false, bool subagentCall = false, int? subagentAgo = null, bool shutDown = false) =>
        new(Now.AddMinutes(-ago), question, working, subagentCall, subagentAgo is { } m ? Now.AddMinutes(-m) : null, shutDown);

    public static TheoryData<string, LiveSignal, LiveState?> Cases() => new()
    {
        { "no activity", LiveSignal.None, null },
        { "at the 60 minute limit", Signal(60), LiveState.UserTurn },
        { "past the 60 minute limit", Signal(61, working: true), null },
        { "shut down", Signal(1, working: true, shutDown: true), null },
        { "a question is open", Signal(30, question: true, working: true), LiveState.WaitingOnUser },
        { "the main agent works", Signal(30, working: true), LiveState.Working },
        { "a background subagent in a long call", Signal(30, subagentCall: true, subagentAgo: 30), LiveState.Working },
        { "a subagent row at 5 minutes", Signal(5, subagentAgo: 5), LiveState.Working },
        { "a subagent row past 5 minutes", Signal(6, subagentAgo: 6), LiveState.UserTurn },
        { "the turn ended", Signal(1), LiveState.UserTurn },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Of_TheFirstLineThatFits_Decides(string name, LiveSignal signal, LiveState? expected) =>
        LiveStates.Of(signal, Now).ShouldBe(expected, name);

    [Fact]
    public async Task Handle_ListsLiveSessions_MostRecentFirst_AndFollowsTheClock()
    {
        static Session Make(string id, LiveSignal live) => new()
        {
            Id = id,
            Source = SessionSource.Claude,
            Title = "t" + id,
            Timing = SessionTiming.Empty with { Live = live },
        };

        var index = Substitute.For<ISessionIndex>();
        index.GetAllAsync(Arg.Any<CancellationToken>()).Returns(new ValueTask<IReadOnlyList<Session>>(
            [Make("a", Signal(20)), Make("b", Signal(2, working: true)), Make("c", Signal(90))]));
        var clock = new Clock();
        var handler = new GetLiveSessionsQueryHandler(index, clock);

        var first = await handler.Handle(new GetLiveSessionsQuery(), TestContext.Current.CancellationToken);
        clock.Time = Now.AddMinutes(45);
        var later = await handler.Handle(new GetLiveSessionsQuery(), TestContext.Current.CancellationToken);

        first.Sessions.ShouldBe([
            new LiveSessionDto("b", "claude", "tb", null, "working"),
            new LiveSessionDto("a", "claude", "ta", null, "userTurn")]);
        later.Sessions.Select(s => s.Id).ShouldBe(["b"]);
    }
}
