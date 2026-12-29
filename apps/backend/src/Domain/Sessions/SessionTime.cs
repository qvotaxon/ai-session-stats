using System;
using System.Collections.Generic;
using System.Linq;

namespace SessionInsights.Domain.Sessions;

/// <summary>The two limits of docs/metrics.md, "Where a session's time went".</summary>
public static class ActivityLimits
{
    /// <summary>Activity rows at most this far apart belong to one activity window.</summary>
    public static readonly TimeSpan Gap = TimeSpan.FromMinutes(5);

    /// <summary>A session whose last activity is longer ago than this is not live.</summary>
    public static readonly TimeSpan LiveFor = TimeSpan.FromMinutes(60);
}

/// <summary>What one event of an agent's transcript says. A call, a prompt and <see cref="Work"/> are activity; the others are marks.</summary>
public enum ActivityKind
{
    Work,
    Prompt,
    QueuedPrompt,
    CallStart,
    CallEnd,
    TurnEnd,
    Abort,

    /// <summary>A row of a report turn: the gap across it is counted in no part.</summary>
    Left,

    /// <summary>A Claude command or bash-mode row: what follows it belongs to no prompt.</summary>
    Command,
}

public enum CallKind
{
    Tool,
    Subagent,
    Question,
}

/// <summary>A time, a kind and an id (of the call, or of the answer that ended a turn): no text and no tool arguments.</summary>
public sealed record ActivityEvent(DateTimeOffset At, ActivityKind Kind, string? CallId = null, CallKind Call = CallKind.Tool);

public sealed record SubagentActivity(string? Type, IReadOnlyList<ActivityEvent> Events);

public sealed record ActivityWindow(DateTimeOffset Start, DateTimeOffset End);

/// <summary>Where the time of one agent went. A value that is not available is null, never 0.</summary>
public sealed record AgentTime(long? WorkingMs, long? BlockedMs, long? WaitingOnSubagentsMs, long? UserTurnMs, long? OtherMs)
{
    public static AgentTime NotAvailable { get; } = new(null, null, null, null, null);
}

public sealed record SubagentTime(string? Type, AgentTime Time);

/// <summary>The last state of a session as its transcript was read. The clock turns it into a <see cref="LiveState"/>.</summary>
public sealed record LiveSignal(
    DateTimeOffset? LastActivityAt,
    bool QuestionOpen,
    bool MainWorking,
    bool SubagentCallOpen,
    DateTimeOffset? LastSubagentActivityAt,
    bool ShutDown)
{
    public static LiveSignal None { get; } = new(null, false, false, false, null, false);
}

public sealed record SessionTiming(AgentTime Main, IReadOnlyList<SubagentTime> Subagents, IReadOnlyList<ActivityWindow> Windows, LiveSignal Live)
{
    public static SessionTiming Empty { get; } = new(AgentTime.NotAvailable, [], [], LiveSignal.None);

    /// <summary>
    /// The agent working time of each prompt of the main agent's activity, in their order (docs/metrics.md, "Agent working
    /// time per prompt"). A value that is not available is null.
    /// </summary>
    public IReadOnlyList<long?> AgentWorkingMs { get; init; } = [];
}

/// <summary>Divides the time of each agent by what it was doing before each gap between two of its rows.</summary>
public static class SessionTimeCalculator
{
    public static SessionTiming Calculate(
        IReadOnlyList<ActivityEvent> main,
        IReadOnlyList<SubagentActivity> subagents,
        IReadOnlyList<SessionPrompt> prompts,
        DateTimeOffset? shutDownAt)
    {
        var mainEvents = InOrder(main);
        var agents = subagents.Select(s => (s.Type, Events: InOrder(s.Events))).ToList();
        var replies = prompts
            .Where(p => p.ReplyMs() is not null)
            .Select(p => new ActivityWindow(p.PrecedingTurnEndedAt!.Value, p.At!.Value))
            .OrderBy(r => r.Start)
            .ToList();

        var walks = agents.Select(a => Walk(a.Events, isMain: false, [], [])).ToList();
        var subagentsBusy = Union(agents.SelectMany((a, i) => Windows(TimesOf(a.Events)).Concat(walks[i].CallSpans)));
        var mainWalk = Walk(mainEvents, isMain: true, replies, subagentsBusy);

        var mainTimes = TimesOf(mainEvents).ToList();
        var subagentTimes = agents.SelectMany(a => TimesOf(a.Events)).ToList();
        var times = mainTimes.Concat(subagentTimes).ToList();
        DateTimeOffset? lastActivity = times.Count > 0 ? times.Max() : null;

        // A call of a subagent that never got a result and was open at an abort or at a prompt not sent while the agent worked was
        // stopped there. One with a result survived, for example in a background subagent, and is closed by that result.
        DateTimeOffset? lastStop = mainEvents.LastOrDefault(e => e.Kind is ActivityKind.Abort or ActivityKind.Prompt)?.At;

        var live = new LiveSignal(
            lastActivity,
            mainWalk.QuestionOpen,
            mainTimes.Count > 0 && (mainWalk.LastOpenCallAt is not null || !mainWalk.Ended),
            walks.Exists(w => w.LastOpenCallAt is { } opened && !(opened <= lastStop)),
            subagentTimes.Count > 0 ? subagentTimes.Max() : null,
            shutDownAt is { } down && lastActivity is { } last && down >= last);

        return new SessionTiming(
            mainWalk.Time,
            [.. agents.Select((a, i) => new SubagentTime(a.Type, walks[i].Time))],
            Windows(times),
            live)
        {
            AgentWorkingMs = mainWalk.PromptWorking,
        };
    }

    private sealed record WalkResult(
        AgentTime Time,
        IReadOnlyList<ActivityWindow> CallSpans,
        DateTimeOffset? LastOpenCallAt,
        bool QuestionOpen,
        bool Ended,
        IReadOnlyList<long?> PromptWorking);

    private sealed class Sums
    {
        public TimeSpan Working;
        public TimeSpan Waiting;
        public TimeSpan User;
        public TimeSpan Other;
    }

    // OrderBy is stable, so events of the same time keep their read order.
    private static List<ActivityEvent> InOrder(IReadOnlyList<ActivityEvent> events) => [.. events.OrderBy(e => e.At)];

    private static IEnumerable<DateTimeOffset> TimesOf(IEnumerable<ActivityEvent> events) =>
        events.Where(e => e.Kind is not (ActivityKind.TurnEnd or ActivityKind.Abort or ActivityKind.Left or ActivityKind.Command)).Select(e => e.At);

    private static List<ActivityWindow> Windows(IEnumerable<DateTimeOffset> times)
    {
        var windows = new List<ActivityWindow>();
        foreach (var time in times.Order())
        {
            if (windows.Count > 0 && time - windows[^1].End <= ActivityLimits.Gap)
            {
                windows[^1] = windows[^1] with { End = time };
            }
            else
            {
                windows.Add(new ActivityWindow(time, time));
            }
        }

        return windows;
    }

    private static List<ActivityWindow> Union(IEnumerable<ActivityWindow> spans)
    {
        var union = new List<ActivityWindow>();
        foreach (var span in spans.OrderBy(s => s.Start))
        {
            if (union.Count > 0 && span.Start <= union[^1].End)
            {
                if (span.End > union[^1].End)
                {
                    union[^1] = union[^1] with { End = span.End };
                }
            }
            else
            {
                union.Add(span);
            }
        }

        return union;
    }

    private static TimeSpan Covered(IReadOnlyList<ActivityWindow> spans, DateTimeOffset from, DateTimeOffset to)
    {
        var covered = TimeSpan.Zero;
        foreach (var span in spans)
        {
            var start = span.Start > from ? span.Start : from;
            var end = span.End < to ? span.End : to;
            if (end > start)
            {
                covered += end - start;
            }
        }

        return covered;
    }

    // replies and subagentsBusy do not overlap among themselves, and are sorted by start.
    private static WalkResult Walk(
        IReadOnlyList<ActivityEvent> events,
        bool isMain,
        IReadOnlyList<ActivityWindow> replies,
        IReadOnlyList<ActivityWindow> subagentsBusy)
    {
        var open = new Dictionary<string, (CallKind Call, DateTimeOffset At)>(StringComparer.Ordinal);
        var spans = new List<ActivityWindow>();
        var sums = new Sums();
        var ended = false;
        var started = false;
        var leftOut = false;
        DateTimeOffset? previous = null;

        // Agent working time per prompt (main agent only): the part of the last prompt, while it is open.
        var promptWorking = new List<long?>();
        var part = TimeSpan.Zero;
        var partOpen = false;
        var partHasRow = false;

        void CloseAll(DateTimeOffset at)
        {
            spans.AddRange(open.Values.Select(c => new ActivityWindow(c.At, at)));
            open.Clear();
        }

        bool Running() => open.Count > 0 || !ended;

        // The one rule for which gaps are working time. Time in which only questions or plan approvals are open is the user's,
        // not the agent's (owner decision, #871). Next to another open call it counts.
        bool CountsAsWorkingTime() => open.Count > 0 ? open.Values.Any(c => c.Call != CallKind.Question) : !ended;

        // A turn still running as the part closes has no known end, unless the next prompt was sent while the agent worked.
        void ClosePart(bool nextSentWhileWorking)
        {
            if (partOpen)
            {
                promptWorking[^1] = partHasRow && (nextSentWhileWorking || !Running()) ? Ms(part) : null;
                partOpen = false;
            }
        }

        void Classify(DateTimeOffset from, DateTimeOffset to)
        {
            var length = to - from;
            if (isMain && open.Count > 0 && open.Values.All(c => c.Call == CallKind.Question))
            {
                sums.User += length;
            }
            else if (open.Count > 0 && open.Values.All(c => c.Call == CallKind.Subagent))
            {
                sums.Waiting += length;
            }
            else if (open.Count > 0 || !ended)
            {
                sums.Working += length;
            }
            else
            {
                var waiting = Covered(subagentsBusy, from, to);
                sums.Waiting += waiting;
                sums.Other += length - waiting;
            }
        }

        void Add(DateTimeOffset from, DateTimeOffset to, bool endsAtPrompt)
        {
            // A prompt that waited for nobody, such as after a killed CLI was resumed.
            if (endsAtPrompt && !replies.Any(r => r.End == to))
            {
                sums.Other += to - from;
                return;
            }

            var at = from;
            foreach (var reply in replies)
            {
                var start = reply.Start > at ? reply.Start : at;
                var end = reply.End < to ? reply.End : to;
                if (end <= start)
                {
                    continue;
                }

                if (start > at)
                {
                    Classify(at, start);
                }

                sums.User += end - start;
                at = end;
            }

            if (to > at)
            {
                Classify(at, to);
            }
        }

        foreach (var e in events)
        {
            switch (e.Kind)
            {
                case ActivityKind.TurnEnd:
                    ended = true;
                    continue;
                case ActivityKind.Abort:
                    CloseAll(e.At);
                    ended = true;
                    continue;
                case ActivityKind.Left:
                    leftOut = true;
                    continue;
                case ActivityKind.Command:
                    ClosePart(nextSentWhileWorking: false);
                    continue;
            }

            // The main agent's time starts at its first prompt, a subagent's at its first row.
            if (!started && (!isMain || e.Kind is ActivityKind.Prompt or ActivityKind.QueuedPrompt))
            {
                started = true;
                previous = null;
            }

            if (started)
            {
                if (previous is { } from && !leftOut)
                {
                    // Judged by the state before the gap. A gap that ends at a prompt not sent while the agent worked is idle.
                    if (partOpen && e.Kind != ActivityKind.Prompt && CountsAsWorkingTime())
                    {
                        part += e.At - from;
                    }

                    Add(from, e.At, isMain && e.Kind == ActivityKind.Prompt);
                }

                previous = e.At;
            }

            leftOut = false;
            if (isMain && e.Kind is ActivityKind.Prompt or ActivityKind.QueuedPrompt)
            {
                ClosePart(nextSentWhileWorking: e.Kind == ActivityKind.QueuedPrompt);
                promptWorking.Add(null);
                part = TimeSpan.Zero;
                partOpen = true;
                partHasRow = false;
            }
            else
            {
                partHasRow = true;
            }

            switch (e.Kind)
            {
                case ActivityKind.CallStart when e.CallId is { } id:
                    open[id] = (e.Call, e.At);
                    ended = false;
                    break;
                case ActivityKind.CallEnd:
                    // The result of a call that an abort closed starts no work.
                    if (e.CallId is { } done && open.Remove(done, out var call))
                    {
                        spans.Add(new ActivityWindow(call.At, e.At));
                        ended = false;
                    }

                    break;
                case ActivityKind.Prompt:
                    CloseAll(e.At);
                    ended = false;
                    break;
                default:
                    ended = false;
                    break;
            }
        }

        DateTimeOffset? lastOpenCallAt = open.Count > 0 ? open.Values.Max(c => c.At) : null;
        var questionOpen = open.Values.Any(c => c.Call == CallKind.Question);
        ClosePart(nextSentWhileWorking: false);
        if (previous is { } lastRow)
        {
            CloseAll(lastRow);
        }

        var time = !started
            ? AgentTime.NotAvailable
            : new AgentTime(Ms(sums.Working), null, Ms(sums.Waiting), isMain ? Ms(sums.User) : null, Ms(sums.Other));
        return new WalkResult(time, spans, lastOpenCallAt, questionOpen, ended, promptWorking);
    }

    private static long Ms(TimeSpan span) => (long)span.TotalMilliseconds;
}
