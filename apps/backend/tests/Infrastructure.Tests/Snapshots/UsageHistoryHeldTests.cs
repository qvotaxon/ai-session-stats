using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.ClaudeTranscriptRows;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>
/// The writer with one session id in more than one project folder, and the held count end to end (#551, ADR-0008, amendment of #580).
/// The real reader, the real consent layer and the real store run; <see cref="WriterScenario.StepAsync"/> asserts the two invariants
/// after every step.
/// </summary>
public sealed class UsageHistoryHeldTests
{
    private static readonly TimeSpan Settled = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan Active = TimeSpan.FromMinutes(1);
    private const string OldFolder = "C:/work/old";

    private static string T(int minute, int hour = 10) => D(20, hour, minute, 12);

    private static string OldCwd => $"\"cwd\":\"{OldFolder}\",";

    [Fact]
    public async Task Writer_SameSessionInTwoProjectFolders_LargerMainSwitches_ContinuationWrittenOtherwiseHeld()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        var hasher = (await s.Fx.Snapshots.GetProjectHasherAsync(CancellationToken.None))!;

        s.Main(Settled, Usr(T(0)), Asst(T(1), "m1", extra: OldCwd), Asst(T(2), "m2"));
        await s.StepAsync();
        s.StoredTurns().ShouldBe(2);

        // The session was copied to another project folder and went on there: the copy is the larger main transcript, so it wins, and it
        // holds everything that is stored. It is a continuation, so it is written, and the copy keeps the old working folder.
        s.Copy("proj2", Settled, Usr(T(0)), Asst(T(1), "m1", extra: OldCwd), Asst(T(2), "m2"), Asst(T(3), "m3"));
        await s.StepAsync();
        s.LastHold.ShouldBeNull();
        s.StoredTurns().ShouldBe(3);
        s.Stored().ShouldAllBe(r => r.ProjectHash == hasher.Hash(OldFolder));
        s.Tracker.Count.ShouldBe(0);

        // A third copy is the largest, but it lacks a message that is stored: it is not a continuation, so it is held and nothing changes.
        var storedBefore = s.Stored();
        s.Copy("proj3", Settled, Usr(T(0), new string('x', 2000)), Asst(T(1), "m1", extra: OldCwd));
        await s.StepAsync();
        s.LastHold.ShouldBe(HoldReason.NotContinuation);
        s.Stored().ShouldBe(storedBefore);
        s.Tracker.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Writer_ActiveSessionInTwoFolders_NotCountedWhileIncomplete()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        s.Main(Active, Usr(T(0)), Asst(T(1), "m1"), Asst(T(2), "m2"));
        await s.StepAsync();

        // The larger copy is still being written and lacks a message: the incomplete read would lower what is stored, which the store
        // answers before the continuation rule. That hold is not in the count.
        s.Copy("proj2", Active, Usr(T(0), new string('x', 2000)), Asst(T(1), "m1"));
        await s.StepAsync();
        s.LastHold.ShouldBe(HoldReason.IncompleteWouldLower);
        s.Tracker.Count.ShouldBe(0);

        // The copy rests: the same signature is read again, now complete, and the hold is the one that counts.
        s.Clock.Advance(TimeSpan.FromMinutes(10));
        await s.StepAsync();
        s.LastHold.ShouldBe(HoldReason.NotContinuation);
        s.Tracker.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Writer_HeldSessions_CountedAndLoggedAsCountOnly()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        s.Tracker.Count.ShouldBeNull("the count is unknown before the first pass has ended");

        s.Main(Settled, Usr(T(0)), Asst(T(1), "m1", extra: OldCwd), Asst(T(2), "m2"));
        await s.StepAsync();
        s.Tracker.Count.ShouldBe(0);

        s.Copy("proj2", Settled, Usr(T(0), new string('x', 2000)), Asst(T(1), "m1", extra: OldCwd));
        await s.StepAsync();
        s.Tracker.Count.ShouldBe(1);

        var last = s.Logger.Entries[^1];
        last.Properties.Values.ShouldContain(1, "the held count is logged");
        foreach (var text in s.Logger.AllText())
        {
            text.ShouldNotContain(s.Id);
            text.ShouldNotContain("proj2");
            text.ShouldNotContain("old");
            text.ShouldNotContain("m1");
        }
    }

    [Fact]
    public async Task Writer_HeldSessions_UnknownBeforeFirstPass()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        s.Tracker.Count.ShouldBeNull("the count is unknown before the first pass has ended");

        s.Main(Settled, Usr(T(0)), Asst(T(1), "m1"));
        await s.StepAsync();
        s.Tracker.Count.ShouldBe(0);
    }

    [Theory]
    [InlineData(HoldReason.FileMissing)]
    [InlineData(HoldReason.NotContinuation)]
    public async Task Writer_HeldSessions_SessionNotReparsedInLaterPass_StaysCounted(HoldReason reason)
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        if (reason == HoldReason.FileMissing)
        {
            s.Main(Settled, Usr(T(0)), Asst(T(1), "m0"));
            s.Sub("1", Settled, Asst(T(2), "m1"));
            await s.StepAsync();
            s.Prune(s.SubPath("1"));
        }
        else
        {
            s.Main(Settled, Usr(T(0)), Asst(T(1), "m1", extra: OldCwd), Asst(T(2), "m2"));
            await s.StepAsync();
            s.Copy("proj2", Settled, Usr(T(0), new string('x', 2000)), Asst(T(1), "m1", extra: OldCwd));
        }

        await s.StepAsync();
        s.LastHold.ShouldBe(reason);
        s.Tracker.Count.ShouldBe(1);
        var parsed = s.ParseCount;

        // The files are unchanged, so the re-parse policy skips the session; it is still discovered, so it is still held.
        await s.StepAsync();
        s.ParseCount.ShouldBe(parsed, "the session was not read again");
        s.Tracker.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Writer_HeldSessions_LeavesCountWhenWritten()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        s.Main(Settled, Usr(T(0)), Asst(T(1), "m1", extra: OldCwd), Asst(T(2), "m2"));
        await s.StepAsync();

        s.Copy("proj2", Settled, Usr(T(0), new string('x', 2000)), Asst(T(1), "m1", extra: OldCwd));
        await s.StepAsync();
        s.LastHold.ShouldBe(HoldReason.NotContinuation);
        s.Tracker.Count.ShouldBe(1);

        // The held copy is replaced by one that holds everything stored and more: a continuation, so it is written and leaves the count.
        s.Copy("proj2", Settled, Usr(T(0), new string('x', 2000)), Asst(T(1), "m1", extra: OldCwd), Asst(T(2), "m2"), Asst(T(3), "m3"));
        await s.StepAsync();
        s.LastHold.ShouldBeNull();
        s.StoredTurns().ShouldBe(3);
        s.Tracker.Count.ShouldBe(0);
    }

    [Fact]
    public async Task Writer_HeldSessions_LatestResultDecidesMembership()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        s.Main(Settled, Usr(T(0)), Asst(T(1), "m1", extra: OldCwd), Asst(T(2), "m2"));
        await s.StepAsync();
        s.Copy("proj2", Settled, Usr(T(0), new string('x', 2000)), Asst(T(1), "m1", extra: OldCwd));
        await s.StepAsync();
        s.LastHold.ShouldBe(HoldReason.NotContinuation);
        s.Tracker.Count.ShouldBe(1);

        // The copy changes and is being written again: the latest result is a hold that does not count, so the session leaves the count.
        s.Copy("proj2", Active, Usr(T(0), new string('x', 2001)), Asst(T(1), "m1", extra: OldCwd));
        await s.StepAsync();
        s.LastHold.ShouldBe(HoldReason.IncompleteWouldLower);
        s.Tracker.Count.ShouldBe(0);

        // It rests: the latest result is a counted reason again, so it returns to the count.
        s.Clock.Advance(TimeSpan.FromMinutes(10));
        await s.StepAsync();
        s.LastHold.ShouldBe(HoldReason.NotContinuation);
        s.Tracker.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Writer_HeldSessions_IncompleteWouldLowerHold_NotCounted()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        s.Main(Active, Usr(T(0)), Asst(T(1), "m1"), Asst(T(2), "m2"));
        await s.PassOnlyAsync();
        s.Main(Active, Usr(T(0)), Asst(T(1), "m1"));
        await s.PassOnlyAsync();

        s.LastHold.ShouldBe(HoldReason.IncompleteWouldLower);
        s.Tracker.Count.ShouldBe(0);
    }

    [Fact]
    public async Task Writer_HeldIncompleteWouldLower_ReparsedOnFirstPassAfterWindowWithSameSignature()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        s.Main(Active, Usr(T(0)), Asst(T(1), "m1"), Asst(T(2), "m2"));
        await s.PassOnlyAsync();

        // The invariants of StepAsync are not asserted here: the complete re-read lowers what the incomplete read had stored.
        // A shorter rewrite while the file is being written: held, and the signature is now fixed.
        s.Main(Active, Usr(T(0)), Asst(T(1), "m1"));
        await s.PassOnlyAsync();
        s.LastHold.ShouldBe(HoldReason.IncompleteWouldLower);
        var parsed = s.ParseCount;

        // Inside the window nothing is read again.
        await s.PassOnlyAsync();
        s.ParseCount.ShouldBe(parsed);

        // The first pass after the window reads it once more, with the files unchanged, and the hold ends.
        s.Clock.Advance(TimeSpan.FromMinutes(10));
        await s.PassOnlyAsync();
        s.ParseCount.ShouldBe(parsed + 1);
        s.LastHold.ShouldBeNull();

        // And once only.
        await s.PassOnlyAsync();
        s.ParseCount.ShouldBe(parsed + 1);
    }
}
