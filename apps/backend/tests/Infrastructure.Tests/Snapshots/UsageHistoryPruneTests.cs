using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.ClaudeTranscriptRows;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>
/// The Claude Code CLI deletes old transcripts, subagent files among them, while the session may still be listed. The usage history
/// writer never counts a message twice and never loses a stored one when that happens (#551, ADR-0008). The store keeps the list of
/// files it wrote for a session, so a file that is gone makes the session held for good as <see cref="HoldReason.FileMissing"/>.
/// Every step runs the pass over the real reader and store; <see cref="WriterScenario.StepAsync"/> asserts the two invariants after it.
/// The first invariant ("the stored turns are the distinct ids over the union of the accepted reads") stays as it is: it is a union over
/// reads the store accepted, so an id that leaves the files after it was written still counts, which is what "none lost" means; and a
/// read that is held is not accepted, so it adds nothing to the union. What changes in these tests is only that the live files no
/// longer hold every written id, so each test also asserts the stored value itself.
/// </summary>
public sealed class UsageHistoryPruneTests
{
    private static readonly TimeSpan Settled = TimeSpan.FromMinutes(30);

    private static string T(int minute) => D(20, 10, minute, 12);

    [Fact]
    public async Task Writer_TranscriptPruned_StoredDaysUnchanged()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        s.Main(Settled, Usr(T(0)), Asst(T(1), "m1"), Asst(D(21, 9, 0, 12), "m2"));
        s.Sub("1", Settled, Asst(T(3), "m3"));
        await s.StepAsync();
        var stored = s.Stored();
        stored.Select(r => r.Day).Distinct().Count().ShouldBe(2);
        s.ParseCount.ShouldBe(1);

        // The main transcript and its subagent file are deleted. The session is no longer discovered, so nothing is parsed or written,
        // and the days and counts that were stored stay as they are.
        s.Prune(s.SubPath("1"));
        s.Prune(s.MainPath);
        await s.StepAsync();

        s.ParseCount.ShouldBe(1);
        s.Stored().ShouldBe(stored);
        s.StoredTurns().ShouldBe(3);
    }

    [Fact]
    public async Task Writer_FileWithLargerRevisionPruned_HeldStoredValueKept()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();

        // Message m1 is in the main file with 10 output tokens and in the subagent file with 50: the larger revision is the one that counts,
        // so it is stored on the subagent slice.
        s.Main(Settled, Usr(T(0)), Asst(T(1), "m1", output: 10));
        s.Sub("1", Settled, Asst(T(2), "m1", output: 50));
        await s.StepAsync();
        var stored = s.Stored();
        stored.Sum(r => r.OutputTokens ?? 0).ShouldBe(50);

        // The subagent file is pruned. A read now would find only the smaller revision and lower the stored value; the session is held.
        s.Prune(s.SubPath("1"));
        await s.StepAsync();

        s.LastHold.ShouldBe(HoldReason.FileMissing);
        s.Stored().ShouldBe(stored);
        s.Stored().Sum(r => r.OutputTokens ?? 0).ShouldBe(50);
    }

    [Fact]
    public async Task Writer_IdInTwoSubagentFilesFirstPruned_CountedOnce()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        s.Main(Settled, Usr(T(0)), Asst(T(1), "m0"));
        s.Sub("1", Settled, Asst(T(2), "m1", output: 10));
        s.Sub("2", Settled, Asst(T(3), "m1", output: 10));
        await s.StepAsync();
        s.StoredTurns().ShouldBe(2);

        s.Prune(s.SubPath("1"));
        await s.StepAsync();

        s.LastHold.ShouldBe(HoldReason.FileMissing);
        s.StoredTurns().ShouldBe(2);
    }

    [Fact]
    public async Task Writer_IdCopiedToSecondFileThenFirstPruned_CountedOnce()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        s.Main(Settled, Usr(T(0)), Asst(T(1), "m0"));
        s.Sub("1", Settled, Asst(T(2), "m1"));
        await s.StepAsync();
        s.StoredTurns().ShouldBe(2);

        // The same message shows up in a second subagent file, which is read completely and replaces the slices: still one message.
        s.Sub("2", Settled, Asst(T(2), "m1"));
        await s.StepAsync();
        s.StoredTurns().ShouldBe(2);

        s.Prune(s.SubPath("1"));
        await s.StepAsync();

        s.LastHold.ShouldBe(HoldReason.FileMissing);
        s.StoredTurns().ShouldBe(2);
    }

    [Fact]
    public async Task Writer_AllHoldersOfSharedIdPruned_StoredCountKept()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();
        s.Main(Settled, Usr(T(0)), Asst(T(1), "m0"));
        s.Sub("1", Settled, Asst(T(2), "m1", tools: Tools(Use("t1", "Bash"))), Res(T(3), "t1"));
        s.Sub("2", Settled, Asst(T(2), "m1", tools: Tools(Use("t1", "Bash"))), Res(T(3), "t1"));
        await s.StepAsync();
        var stored = s.Stored();
        s.StoredTurns().ShouldBe(2);
        s.StoredToolCalls().ShouldBe(1);

        // Every file that holds m1 is deleted: nothing in the files shows it any more, and the stored count stays.
        s.Prune(s.SubPath("1"));
        s.Prune(s.SubPath("2"));
        await s.StepAsync();

        s.LastHold.ShouldBe(HoldReason.FileMissing);
        s.Stored().ShouldBe(stored);
        s.StoredTurns().ShouldBe(2);
        s.StoredToolCalls().ShouldBe(1);
    }

    [Fact]
    public async Task Writer_SubagentFileWithoutSlicePruned_MainSubagentInvocationsKept()
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();

        // The main transcript calls a subagent; the subagent file holds no counted message, so no slice belongs to it.
        s.Main(Settled, Usr(T(0)), Asst(T(1), "m0", tools: Tools(AgentUse("t1", "reviewer"))), Res(T(4), "t1"));
        s.Sub("1", Settled, Usr(T(2)));
        await s.StepAsync();
        var stored = s.Stored();
        stored.Sum(r => r.SubagentInvocations ?? 0).ShouldBe(1);
        stored.ShouldAllBe(r => r.FileKey == stored[0].FileKey, "only the main transcript has a slice");

        // The subagent file is pruned. The index still lists it for the session, so the session is held and the main slice is kept.
        s.Prune(s.SubPath("1"));
        await s.StepAsync();

        s.LastHold.ShouldBe(HoldReason.FileMissing);
        s.Stored().ShouldBe(stored);
        s.Stored().Sum(r => r.SubagentInvocations ?? 0).ShouldBe(1);
    }

    /// <summary>Every order of pruning one file, or two files in the same step, over three subagent files: twelve sequences.</summary>
    public static TheoryData<string> PruneSequences()
    {
        var data = new TheoryData<string>();
        string[] files = ["a", "b", "c"];
        foreach (var sequence in Sequences(files.ToList()))
        {
            data.Add(string.Join('|', sequence.Select(step => string.Concat(step))));
        }

        return data;
    }

    private static IEnumerable<List<string[]>> Sequences(List<string> left)
    {
        if (left.Count == 0)
        {
            yield return [];
            yield break;
        }

        var blocks = left.Select(f => new[] { f }).Concat(
            left.SelectMany((f, i) => left.Skip(i + 1).Select(g => new[] { f, g })));
        foreach (var block in blocks)
        {
            foreach (var rest in Sequences([.. left.Except(block)]))
            {
                yield return [block, .. rest];
            }
        }
    }

    [Theory]
    [MemberData(nameof(PruneSequences))]
    public async Task Writer_EveryPruneSequenceOfThreeSubagentFiles_NoIdCountedTwiceNoneLost(string sequence)
    {
        var s = new WriterScenario();
        await s.GiveHistoryAsync();

        // Ids shared by every pair and by all three, with different revisions in each file so that the kept revision differs; one
        // tool_use id is shared by two files.
        s.Main(Settled, Usr(T(0)), Asst(T(1), "m0"));
        s.Sub("a", Settled, Asst(T(2), "ua"), Asst(T(3), "ab", output: 10), Asst(T(4), "ac", output: 20), Asst(T(5), "abc", output: 10),
            Asst(T(6), "ta", tools: Tools(Use("shared", "Bash"))), Res(T(7), "shared"));
        s.Sub("b", Settled, Asst(T(8), "ub"), Asst(T(9), "ab", output: 20), Asst(T(10), "bc", output: 10), Asst(T(11), "abc", output: 30),
            Asst(T(12), "tb", tools: Tools(Use("shared", "Bash"))), Res(T(13), "shared"));
        s.Sub("c", Settled, Asst(T(14), "uc"), Asst(T(15), "ac", output: 10), Asst(T(16), "bc", output: 10), Asst(T(17), "abc", output: 20));
        await s.StepAsync();
        var stored = s.Stored();
        var turns = s.StoredTurns();
        var toolCalls = s.StoredToolCalls();
        turns.ShouldBe(10, "m0, three unique ids, three pair ids, one triple id, and the two tool rows");
        toolCalls.ShouldBe(1, "the shared tool_use id is one call");

        foreach (var step in sequence.Split('|'))
        {
            foreach (var file in step)
            {
                s.Prune(s.SubPath(file.ToString()));
            }

            await s.StepAsync();

            s.LastHold.ShouldBe(HoldReason.FileMissing, $"after pruning {step}");
            s.Stored().ShouldBe(stored, $"after pruning {step}: nothing stored may change");
            s.StoredTurns().ShouldBe(turns);
            s.StoredToolCalls().ShouldBe(toolCalls);
        }
    }
}
