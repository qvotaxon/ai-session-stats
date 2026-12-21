using System;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.ClaudeTranscriptRows;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>
/// The usage history writer never counts a message twice across reads of one live session (#551, ADR-0008). Each step runs the pass over
/// the real Claude reader and the real store, and <see cref="WriterScenario.StepAsync"/> asserts the two invariants after every one.
/// </summary>
public sealed class UsageHistoryDoubleCountTests
{
    private static readonly TimeSpan Settled = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan Active = TimeSpan.FromMinutes(1);

    private static string T(int minute, int hour = 10) => D(20, hour, minute, 12);

    [Fact]
    public async Task Writer_ReindexSameSessions_NoDoubleCount()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        s.Main(Settled, Usr(T(0)), Asst(T(1), "m1", tools: Tools(Use("t1", "Bash"))), Res(T(2), "t1"), Asst(T(3), "m2"));
        s.Sub("1", Settled, Asst(T(4), "m3", tools: Tools(Use("t2", "Read"))), Res(T(5), "t2"));

        await s.StepAsync();
        var first = s.Stored();
        s.StoredTurns().ShouldBe(3);
        s.StoredToolCalls().ShouldBe(2);

        // Nothing changed: the pass does not read the session again.
        await s.StepAsync();
        s.ParseCount.ShouldBe(1);

        // The files are touched, so the session is read again from the first line: the same rows replace the same rows.
        s.Touch(s.MainPath, TimeSpan.FromMinutes(20));
        await s.StepAsync();
        s.ParseCount.ShouldBe(2);
        s.Stored().ShouldBe(first);

        // The process starts again and re-reads every session: the same again.
        s.Restart();
        await s.StepAsync();
        s.ParseCount.ShouldBe(3);
        s.Stored().ShouldBe(first);
        s.StoredTurns().ShouldBe(3);
        s.StoredToolCalls().ShouldBe(2);
    }

    [Fact]
    public async Task Writer_AttributionCorrectedByCompleteRead_ReplacesNotDuplicates()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();

        // The session is still being written. The subagent file has message m1; the main file does not have it yet.
        s.Main(Active, Usr(T(0)), Asst(T(1), "m0"));
        s.Sub("1", Active, Asst(T(2), "m1", output: 10));
        await s.StepAsync();
        s.StoredTurns().ShouldBe(2);
        s.Stored().ShouldContain(r => r.SubagentAssistantTurns == 1);

        // The main file now has the same message with more tokens, so the message belongs to the main transcript. The read is still
        // incomplete and would lower the subagent slice, so the store holds the session and keeps what it has.
        s.Main(Active, Usr(T(0)), Asst(T(1), "m0"), Asst(T(3), "m1", output: 20));
        await s.StepAsync();
        s.LastHold.ShouldBe(HoldReason.IncompleteWouldLower);
        s.StoredTurns().ShouldBe(2);

        // The files rest, the session is read again completely, and the subagent slice is replaced, not added to.
        s.Clock.Advance(TimeSpan.FromMinutes(10));
        await s.StepAsync();
        s.LastHold.ShouldBeNull();
        s.StoredTurns().ShouldBe(2);
        s.Stored().ShouldAllBe(r => r.SubagentAssistantTurns == null || r.SubagentAssistantTurns == 0);
        s.Stored().ShouldContain(r => r.AssistantTurns == 2);
    }

    [Fact]
    public async Task Writer_TimeZoneChangedOnCompleteReread_NoDoubleCount()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        s.Main(Settled, Usr(T(0, hour: 23)), Asst(T(30, hour: 23), "m1"), Asst(T(40, hour: 23), "m2"));

        await s.StepAsync();
        s.Stored().ShouldAllBe(r => r.Day == new DateOnly(2026, 12, 20));
        s.StoredTurns().ShouldBe(2);

        // The machine now lives two hours east: the same messages fall on the next local day, and the complete read replaces the slice.
        s.Zone.Zone = TimeZoneInfo.CreateCustomTimeZone("east", TimeSpan.FromHours(2), "east", "east");
        s.Touch(s.MainPath, TimeSpan.FromMinutes(20));
        await s.StepAsync();

        s.ParseCount.ShouldBe(2);
        s.Stored().ShouldAllBe(r => r.Day == new DateOnly(2026, 12, 21));
        s.StoredTurns().ShouldBe(2);
    }

    [Fact]
    public async Task Writer_IdMovesOutOfActiveFile_HeldThenWrittenOnceComplete()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        s.Main(Active, Usr(T(0)), Asst(T(1), "m1"), Asst(T(2), "m2"));
        s.Sub("1", Active, Asst(T(3), "m3"));
        await s.StepAsync();
        s.StoredTurns().ShouldBe(3);

        // m3 leaves the subagent file that is being written and shows up in the main file. The incomplete read would drop the subagent
        // slice, so the session is held and nothing changes in the store.
        s.Main(Active, Usr(T(0)), Asst(T(1), "m1"), Asst(T(2), "m2"), Asst(T(3), "m3"));
        s.Sub("1", Active, Usr(T(4)));
        var storedBefore = s.Stored();
        await s.StepAsync();
        s.LastHold.ShouldBe(HoldReason.IncompleteWouldLower);
        s.Stored().ShouldBe(storedBefore);

        // Once the files rest, one complete read writes the message under the main file only.
        s.Clock.Advance(TimeSpan.FromMinutes(10));
        await s.StepAsync();
        s.LastHold.ShouldBeNull();
        s.StoredTurns().ShouldBe(3);
        s.Stored().ShouldAllBe(r => r.SubagentAssistantTurns == null || r.SubagentAssistantTurns == 0);
        s.Stored().ShouldContain(r => r.AssistantTurns == 3);
    }
}
