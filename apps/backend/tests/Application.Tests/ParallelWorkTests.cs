using System;
using System.Linq;
using SessionInsights.Domain.Sessions;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests;

/// <summary>Parallel tasks (b) (#256). Windows are pairs of minutes.</summary>
public sealed class ParallelWorkTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 10, 10, 0, 0, TimeSpan.Zero);

    private static Session Make(string id, SessionSource source, params int[] minutes) => new()
    {
        Id = id,
        Source = source,
        Timing = SessionTiming.Empty with
        {
            Windows = [.. minutes.Chunk(2).Select(w => new ActivityWindow(Start.AddMinutes(w[0]), Start.AddMinutes(w[1])))],
        },
    };

    [Theory]
    [InlineData(new[] { 30, 40 }, SessionSource.Claude, 0)] // apart
    [InlineData(new[] { 20, 30 }, SessionSource.Claude, 1)] // touching
    [InlineData(new[] { 12, 15 }, SessionSource.Claude, 1)] // inside
    [InlineData(new[] { 10, 20 }, SessionSource.Claude, 1)] // equal
    [InlineData(new[] { 15, 15 }, SessionSource.Claude, 1)] // one row only
    [InlineData(new[] { 0, 11, 19, 25 }, SessionSource.Claude, 1)] // overlaps twice, counts once
    [InlineData(new[] { 0, 5, 40, 50 }, SessionSource.Claude, 0)] // open around it, but idle
    [InlineData(new[] { 10, 20 }, SessionSource.Copilot, 0)] // other source
    public void OtherActiveSessions_CountsOverlappingSessionsOfTheSameSource(int[] other, SessionSource source, int expected)
    {
        var session = Make("a", SessionSource.Claude, 10, 20);

        ParallelWork.OtherActiveSessions(session, [session, Make("b", source, other)]).ShouldBe(expected);
    }

    [Fact]
    public void OtherActiveSessions_ThreeOfOneSourceAndOneOfTheOther_GivesEachItsCount()
    {
        Session[] all =
        [
            Make("a", SessionSource.Claude, 0, 10),
            Make("b", SessionSource.Claude, 5, 30),
            Make("c", SessionSource.Claude, 20, 40),
            Make("d", SessionSource.Copilot, 0, 40),
        ];

        all.Select(s => ParallelWork.OtherActiveSessions(s, all)).ShouldBe([1, 2, 1, 0]);
    }

    [Fact]
    public void OtherActiveSessions_WithoutAWindow_IsNotAvailable()
    {
        var session = Make("a", SessionSource.Claude);

        ParallelWork.OtherActiveSessions(session, [session]).ShouldBeNull();
    }
}
