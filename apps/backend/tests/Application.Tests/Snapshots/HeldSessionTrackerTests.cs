using System.Linq;
using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.Snapshots;

/// <summary>The count of sessions the store holds for good or until a better copy shows (ADR-0008, amendment of #580): in memory, a count only.</summary>
public sealed class HeldSessionTrackerTests
{
    private static SessionKey Key(string id) => new("claude", id);

    private static HeldSession Held(string id, HoldReason reason) => new("claude", id, reason);

    /// <summary>A pass whose batch was written: <paramref name="parsed"/> are the sessions in the batch, <paramref name="discovered"/> the ones still in the filtered list.</summary>
    private static HeldPassOutcome Written(string[] discovered, string[] parsed, params HeldSession[] held) =>
        new(true, [.. discovered.Select(Key)], [.. parsed.Select(Key)], held);

    [Fact]
    public void HeldSessions_UnknownBeforeFirstPass()
    {
        new HeldSessionTracker().Count.ShouldBeNull();
    }

    [Fact]
    public void HeldSessions_PassWithNothingToWrite_CountIsZero()
    {
        var tracker = new HeldSessionTracker();

        tracker.Apply(Written(["a"], []));

        tracker.Count.ShouldBe(0);
    }

    [Theory]
    [InlineData(HoldReason.FileMissing, 1)]
    [InlineData(HoldReason.NotContinuation, 1)]
    [InlineData(HoldReason.IncompleteWouldLower, 0)]
    [InlineData(HoldReason.NamesKept, 0)]
    public void HeldSessions_LatestResultDecidesMembership(HoldReason reason, int expected)
    {
        var tracker = new HeldSessionTracker();

        tracker.Apply(Written(["a"], ["a"], Held("a", reason)));

        tracker.Count.ShouldBe(expected);
    }

    [Fact]
    public void HeldSessions_LeavesCountWhenWritten()
    {
        var tracker = new HeldSessionTracker();
        tracker.Apply(Written(["a"], ["a"], Held("a", HoldReason.NotContinuation)));

        tracker.Apply(Written(["a"], ["a"]));

        tracker.Count.ShouldBe(0);
    }

    [Fact]
    public void HeldSessions_HeldForAnotherReasonLater_LeavesCountWhenReasonIsNotCounted()
    {
        var tracker = new HeldSessionTracker();
        tracker.Apply(Written(["a"], ["a"], Held("a", HoldReason.FileMissing)));

        tracker.Apply(Written(["a"], ["a"], Held("a", HoldReason.IncompleteWouldLower)));

        tracker.Count.ShouldBe(0);
    }

    [Fact]
    public void HeldSessions_SessionNotReparsedInLaterPass_StaysCounted()
    {
        var tracker = new HeldSessionTracker();
        tracker.Apply(Written(["a", "b"], ["a", "b"], Held("a", HoldReason.FileMissing)));

        tracker.Apply(Written(["a", "b"], ["b"]));

        tracker.Count.ShouldBe(1);
    }

    [Fact]
    public void HeldSessions_ExcludedOrNoLongerDiscovered_LeavesCount()
    {
        var tracker = new HeldSessionTracker();
        tracker.Apply(Written(["a", "b"], ["a", "b"], Held("a", HoldReason.FileMissing), Held("b", HoldReason.NotContinuation)));

        tracker.Apply(Written(["b"], []));

        tracker.Count.ShouldBe(1);
    }

    [Fact]
    public void HeldSessions_SameIdInTwoSources_CountedSeparately()
    {
        var tracker = new HeldSessionTracker();

        tracker.Apply(new HeldPassOutcome(
            true,
            [new SessionKey("claude", "a"), new SessionKey("copilot", "a")],
            [new SessionKey("claude", "a"), new SessionKey("copilot", "a")],
            [new HeldSession("claude", "a", HoldReason.FileMissing), new HeldSession("copilot", "a", HoldReason.FileMissing)]));

        tracker.Count.ShouldBe(2);
    }

    [Fact]
    public void HeldSessions_RefusedBatch_MembershipUnchanged()
    {
        var tracker = new HeldSessionTracker();
        tracker.Apply(Written(["a"], ["a"], Held("a", HoldReason.FileMissing)));

        tracker.Apply(new HeldPassOutcome(false, [], [Key("a")], []));

        tracker.Count.ShouldBe(1);
    }

    [Fact]
    public void HeldSessions_RefusedFirstBatch_StillUnknown()
    {
        var tracker = new HeldSessionTracker();

        tracker.Apply(new HeldPassOutcome(false, [Key("a")], [Key("a")], []));

        tracker.Count.ShouldBeNull();
    }

    [Fact]
    public void HeldSessions_ConsentNotGiven_CountUnknownAgain()
    {
        var tracker = new HeldSessionTracker();
        tracker.Apply(Written(["a"], ["a"], Held("a", HoldReason.FileMissing)));

        tracker.Reset();

        tracker.Count.ShouldBeNull();
        tracker.Apply(Written(["a"], []));
        tracker.Count.ShouldBe(0);
    }
}
