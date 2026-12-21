using System.Collections.Generic;
using System.Linq;

namespace SessionInsights.Application.Snapshots;

/// <summary>The sessions that the usage history writer holds back, as a count (ADR-0008, amendment of #580). Null while it is not known.</summary>
public interface IHeldSessionCount
{
    /// <summary>
    /// The number of sessions whose latest store result since start is a hold with the reason <c>FileMissing</c> or <c>NotContinuation</c>;
    /// null until the first pass has ended, and again after the writer left the state <c>given</c>.
    /// </summary>
    int? Count { get; }
}

/// <summary>A session as the writer knows it: its source and its id, never a path or a name.</summary>
public readonly record struct SessionKey(string Source, string SessionId);

/// <summary>What one pass of the writer learned about its sessions.</summary>
/// <param name="BatchWritten">The store wrote the batch (a pass with nothing to write counts as written). A refused batch changes no membership.</param>
/// <param name="Discovered">The sessions the pass found, after the filtered session list.</param>
/// <param name="Parsed">The sessions in the batch.</param>
/// <param name="Held">The sessions the store held out of the batch.</param>
public sealed record HeldPassOutcome(
    bool BatchWritten,
    IReadOnlyCollection<SessionKey> Discovered,
    IReadOnlyCollection<SessionKey> Parsed,
    IReadOnlyList<HeldSession> Held);

/// <summary>Keeps the held sessions in memory only. Not thread safe: the one writer loop calls it.</summary>
public sealed class HeldSessionTracker : IHeldSessionCount
{
    private readonly HashSet<SessionKey> members = [];
    private bool known;

    public int? Count => known ? members.Count : null;

    public void Apply(HeldPassOutcome outcome)
    {
        if (!outcome.BatchWritten)
        {
            return;
        }

        // A session that is no longer discovered or is excluded leaves the count; one that was in the batch takes the latest result.
        var discovered = outcome.Discovered.ToHashSet();
        members.RemoveWhere(m => !discovered.Contains(m));
        foreach (var key in outcome.Parsed)
        {
            members.Remove(key);
        }

        foreach (var held in outcome.Held.Where(h => h.Reason is HoldReason.FileMissing or HoldReason.NotContinuation))
        {
            members.Add(new SessionKey(held.Source, held.SessionId));
        }

        known = true;
    }

    /// <summary>The writer left <c>given</c>, or its epoch changed: the count is unknown until the next pass has ended.</summary>
    public void Reset()
    {
        members.Clear();
        known = false;
    }
}
