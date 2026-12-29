using System;
using System.Collections.Generic;
using System.Linq;
using SessionInsights.Domain.Sessions;

namespace SessionInsights.Infrastructure.Sessions;

/// <summary>The activity events of one agent, as a reader comes across its rows. It is given no tool arguments and no text.</summary>
internal sealed class AgentActivity
{
    private readonly List<ActivityEvent> events = [];
    private DateTimeOffset? last;

    public IReadOnlyList<ActivityEvent> Events => events;

    /// <summary>Claude: one answer is several rows. A next row of the same answer takes back the end of the turn the row before gave.</summary>
    public void Continue(string answerId)
    {
        var end = events.FindLastIndex(e => e.Kind == ActivityKind.TurnEnd);
        if (end >= 0 && events[end].CallId == answerId)
        {
            events.RemoveAt(end);
        }
    }

    public void Add(DateTimeOffset? at, ActivityKind kind, string? callId = null, CallKind call = CallKind.Tool)
    {
        // A row without a time takes that of the row before it; one before any time is dropped.
        last = at ?? last;
        if (last is { } time)
        {
            events.Add(new ActivityEvent(time.AddTicks(-(time.Ticks % TimeSpan.TicksPerMillisecond)), kind, callId, call));
        }
    }
}

/// <summary>The agents of one session, for where its time went and what it is doing now (#256).</summary>
internal sealed class SessionActivityLog
{
    private readonly OrderedDictionary<string, AgentActivity> subagents = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> typeByAgent = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> callByAgent = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> typeByCall = new(StringComparer.Ordinal);
    private readonly HashSet<string> subagentCalls = new(StringComparer.Ordinal);

    public AgentActivity Main { get; } = new();

    public AgentActivity Subagent(string key)
    {
        if (!subagents.TryGetValue(key, out var activity))
        {
            activity = new AgentActivity();
            subagents.Add(key, activity);
        }

        return activity;
    }

    /// <summary>A clarifying question of the agent; a plan approval is not one.</summary>
    public static bool IsQuestionTool(string? toolName) => toolName is "AskUserQuestion" or "ask_user";

    public static CallKind CallKindOf(string? toolName) => toolName switch
    {
        "Agent" or "Task" or "task" => CallKind.Subagent,
        "ExitPlanMode" or "exit_plan_mode" => CallKind.Question,
        _ => IsQuestionTool(toolName) ? CallKind.Question : CallKind.Tool,
    };

    /// <summary>Claude: the tool call that started a subagent names its type, and the call's result names the subagent.</summary>
    public void TypeOfCall(string callId, string type) => typeByCall[callId] = type;

    public void StartedByCall(string agent, string callId) => callByAgent[agent] = callId;

    /// <summary>Copilot: <c>subagent.started</c> names the tool call, whose id is also the subagent's.</summary>
    public void SubagentStarted(string callId, string? type)
    {
        subagentCalls.Add(callId);
        if (type is { Length: > 0 })
        {
            typeByAgent[callId] = type;
        }
    }

    public SessionTiming Build(IReadOnlyList<SessionPrompt> prompts, DateTimeOffset? shutDownAt) => SessionTimeCalculator.Calculate(
        Resolve(Main.Events),
        [.. subagents.Where(s => s.Value.Events.Count > 0).Select(s => new SubagentActivity(TypeOf(s.Key), Resolve(s.Value.Events)))],
        prompts,
        shutDownAt);

    private string? TypeOf(string agent) =>
        typeByAgent.TryGetValue(agent, out var type) ? type
        : callByAgent.TryGetValue(agent, out var call) ? typeByCall.GetValueOrDefault(call)
        : null;

    private IReadOnlyList<ActivityEvent> Resolve(IReadOnlyList<ActivityEvent> events) =>
        [.. events.Select(e => e.CallId is { } id && subagentCalls.Contains(id) ? e with { Call = CallKind.Subagent } : e)];
}
