using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Domain.Reports;
using SessionInsights.Domain.Sessions;
using YamlDotNet.Serialization;

namespace SessionInsights.Infrastructure.Sessions;

internal sealed class CopilotSessionReader(
    IFileSystem fs,
    IOptions<SessionInsightsOptions> options,
    ILogger<CopilotSessionReader> logger,
    TimeProvider clock,
    IContributionIdBuilder ids,
    SessionLinkGuard? guard = null) : ISessionSourceReader
{
    private readonly SessionLinkGuard links = guard ?? SessionLinkGuard.OnDisk(fs);
    private int lastSkipped;

    private static readonly HashSet<string> WantedTypes =
    [
        "session.start", "session.shutdown", "user.message", "assistant.turn_start", "tool.execution_start", "tool.execution_complete",
        "hook.start", "hook.end", "subagent.started", "skill.invoked", "skill.invoked_ref", "session.usage_record", "session.usage_checkpoint", "session.compaction_complete", "abort",
        "permission.completed", "assistant.turn_end", "assistant.message", "subagent.completed",
    ];

    // Read for the activity of an agent only (#256).
    private static readonly string[] ActivityOnlyTypes = ["assistant.message", "subagent.completed"];

    // The five denial kinds of the Copilot SDK. A permission.completed with any other kind is never attributed.
    private static readonly HashSet<string> PermissionDenialKinds = new(StringComparer.Ordinal)
    {
        "denied-by-rules",
        "denied-interactively-by-user",
        "denied-no-approval-rule-and-could-not-request-from-user",
        "denied-by-content-exclusion-policy",
        "denied-by-permission-request-hook",
    };

    private enum Decider
    {
        Person,
        Automatic,
        NotRecorded,
    }

    public SessionSource Source => SessionSource.Copilot;

    public IReadOnlyList<SessionFileGroup> Discover()
    {
        var root = options.Value.ResolveCopilotRoot();
        if (!fs.Directory.Exists(root))
        {
            return [];
        }

        var groups = new List<SessionFileGroup>();
        var skipped = 0;
        bool Allowed(string path)
        {
            if (links.Allows(path))
            {
                return true;
            }

            skipped++;
            return false;
        }

        foreach (var dir in ReadRoot(root))
        {
            var id = fs.Path.GetFileName(dir);
            var events = fs.Path.Combine(dir, "events.jsonl");
            // The folder is judged before anything below it is looked at, and each file before it is used.
            if (!SessionIdFormat.IsValid(id) || !Allowed(dir) || !Allowed(events) || !fs.File.Exists(events))
            {
                continue;
            }

            var files = new List<string> { events };
            var workspace = fs.Path.Combine(dir, "workspace.yaml");
            if (Allowed(workspace) && fs.File.Exists(workspace))
            {
                files.Add(workspace);
            }

            groups.Add(new SessionFileGroup(id, SessionFileGroup.SignatureOf(fs, files), files));
        }

        ReportSkipped(skipped);
        return groups;
    }

    private string[] ReadRoot(string root)
    {
        try
        {
            return fs.Directory.GetDirectories(root);
        }
        catch (DirectoryNotFoundException ex)
        {
            // No exception object: a file exception names the folder, which holds the user name (ADR-0008).
            logger.LogWarning("Could not read the Copilot session folder ({ExceptionType})", ex.GetType().Name);
            return [];
        }
    }

    // Only a count, never a path, and only when it changes: discovery runs at every index refresh.
    private void ReportSkipped(int skipped)
    {
        if (skipped != lastSkipped && skipped > 0)
        {
            logger.LogWarning("Skipped {SkippedCount} linked entries below the Copilot session folder", skipped);
        }

        lastSkipped = skipped;
    }

    public Session? Parse(SessionFileGroup group, DateTimeOffset now) =>
        ParseWithContributions(group, now, ParseOptions.Default)?.Session;

    public ParseResult? ParseWithContributions(SessionFileGroup group, DateTimeOffset now, ParseOptions options)
    {
        try
        {
            return ParseCore(group, now, options);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // No exception object: a file exception names the transcript path, which holds the user name (ADR-0008).
            logger.LogWarning("Could not read Copilot session {SessionId} ({ExceptionType})", group.SessionId, ex.GetType().Name);
            return null;
        }
    }

    private ParseResult ParseCore(SessionFileGroup group, DateTimeOffset now, ParseOptions parse)
    {
        var contributions = parse.Contributions || parse.Names
            ? new CopilotContributions(group.SessionId, parse.Contributions, parse.Names, clock, ids, parse.NotBefore)
            : null;
        var malformedLines = false;
        var eventsPath = group.Files[0];
        var workspace = ReadWorkspace(group.Files.Skip(1).FirstOrDefault());
        var acc = new SessionAccumulator();
        var skillPrompts = new List<SkillPrompt>();
        var timeline = new CopilotPromptTimeline();
        var activity = new SessionActivityLog();
        DateTimeOffset? shutDownAt = null;

        var shutdown = new ModelAggregate();
        var pending = new ModelAggregate();
        var windowPending = new ModelAggregate();
        var windowBeforeShutdown = new ModelAggregate();
        var models = new HashSet<string>(StringComparer.Ordinal);
        var toolStarts = new Dictionary<string, (string Name, DateTimeOffset? At, bool InWindow, bool Child)>(StringComparer.Ordinal);
        var hookStarts = new Dictionary<string, (DateTimeOffset? At, bool InWindow)>(StringComparer.Ordinal);
        var deniedCallIds = new List<string>();
        var questionCalls = new HashSet<string>(StringComparer.Ordinal);
        var deciders = new Dictionary<string, Decider>(StringComparer.Ordinal);

        var inWindow = false;
        var hasReportTurn = false;
        var shutdownCount = 0;
        double premium = 0, nanoAiu = 0, pendingPremium = 0, checkpointNano = 0;
        var shutdownReportedPremium = false;
        var shutdownReportedNano = false;
        long apiDuration = 0, pendingApiDuration = 0, pendingRequests = 0;
        long added = 0, removed = 0, files = 0;
        string? firstUserMessage = null;
        string? firstHumanMessage = null;
        string? recap = null;
        DateTimeOffset? recapAt = null;
        DateTimeOffset? sessionStart = null;
        string? cliVersion = null;

        using var stream = fs.File.OpenRead(eventsPath);
        // A skipped line that is read for activity only loses no figure, so it does not mark the session as incomplete.
        var activityOnly = false;
        bool Wants(string line)
        {
            activityOnly = IsActivityOnly(line);
            return WantsLine(line);
        }

        foreach (var doc in JsonLines.Read(stream, Wants, () => malformedLines |= !activityOnly))
        {
            using (doc)
            {
                JsonElement? root = doc.RootElement;
                var type = root.Str("type");
                var data = root.Get("data");
                var at = root.Time("timestamp");

                // A turn with a non-empty string agentId belongs to a subagent, and so does a tool event that names its parent call.
                var agentKey = root.Str("agentId") is { Length: > 0 } agentId ? agentId
                    : data.Str("parentToolCallId") is { Length: > 0 } parentCall ? parentCall : null;
                var agent = agentKey is null ? activity.Main : activity.Subagent(agentKey);

                // Read for the activity of an agent only (#256): they change no other figure.
                if (ActivityOnlyTypes.Contains(type))
                {
                    agent.Add(at, inWindow ? ActivityKind.Left : ActivityKind.Work);
                    continue;
                }

                // Neither type is session activity: a permission event and the end of a turn are only read for what they say.
                if (type is not ("permission.completed" or "assistant.turn_end"))
                {
                    acc.Seen(at);
                }

                timeline.Seen(at);

                // Every completion counts for the waits per prompt (#870); the denial split below reads only denials.
                if (type == "permission.completed" && !inWindow)
                {
                    timeline.PermissionCompleted(data.Str("requestId"), data.Get("result").Str("kind"), data.Str("decisionSource"));
                }

                switch (type)
                {
                    case "session.start":
                        sessionStart = data.Time("startTime") ?? at;
                        cliVersion = data.Str("copilotVersion");
                        break;

                    case "user.message":
                        // A subagent prompt (agentId) or a system-written message (source) is not a prompt the user wrote.
                        if (!string.IsNullOrEmpty(root.Str("agentId")) || !string.IsNullOrEmpty(data.Str("source")))
                        {
                            agent.Add(at, inWindow ? ActivityKind.Left : ActivityKind.Work);
                            break;
                        }

                        var content = data.Str("content")?.Trim();
                        firstHumanMessage ??= content;
                        if (string.Equals(content, ReportConstants.Prompt, StringComparison.OrdinalIgnoreCase))
                        {
                            inWindow = true;
                            hasReportTurn = true;
                            timeline.Report();
                            agent.Add(at, ActivityKind.Left);
                        }
                        else
                        {
                            inWindow = false;
                            firstUserMessage ??= content;
                            acc.UserTurns++;
                            timeline.Prompt(root.Str("id"), at, data.Str("delivery") is "steering" or "queued");
                            agent.Add(at, data.Str("delivery") is "steering" or "queued" ? ActivityKind.QueuedPrompt : ActivityKind.Prompt);
                            contributions?.Count(at);
                            if (!string.IsNullOrWhiteSpace(content))
                            {
                                skillPrompts.Add(new SkillPrompt(content, at));
                            }

                        }

                        break;

                    // An interruption by the user: the main agent only, and never inside a report turn.
                    case "abort" when !inWindow && string.IsNullOrEmpty(root.Str("agentId")) && data.Str("reason") is "user_initiated" or "user_abort":
                        acc.Interruptions++;
                        acc.Event(SessionEventKind.Interruption, at);
                        timeline.TurnEnd(at);
                        agent.Add(at, ActivityKind.Work);
                        agent.Add(at, ActivityKind.Abort);
                        break;

                    case "assistant.turn_end" when !inWindow && string.IsNullOrEmpty(root.Str("agentId")):
                        timeline.TurnEnd(at);
                        activity.Main.Add(at, ActivityKind.TurnEnd);
                        break;

                    case "session.compaction_complete":
                        if (OverviewOf(data.Str("summaryContent")) is { } overview)
                        {
                            recap = overview;
                            recapAt = at;
                        }

                        // A timeline marker (#871): the main agent only, and only a compaction that was applied.
                        if (!inWindow && string.IsNullOrEmpty(root.Str("agentId")) && data.Bool("success") != false && data.Str("outcome") is null or "applied")
                        {
                            acc.Event(SessionEventKind.Compaction, at);
                        }

                        break;

                    // A turn with a non-empty string agentId belongs to a subagent; a missing, empty or non-string agentId is the main agent.
                    case "assistant.turn_start" when !inWindow:
                        if (string.IsNullOrEmpty(root.Str("agentId")))
                        {
                            acc.AssistantTurns++;
                        }
                        else
                        {
                            acc.SubagentAssistantTurns++;
                        }

                        agent.Add(at, ActivityKind.Work);

                        // A turn adds no stored counter, but it creates the row of its day.
                        contributions?.Count(at);

                        break;

                    case "tool.execution_start" when data.Str("toolCallId") is { } callId:
                        toolStarts[callId] = (data.Str("toolName") ?? "unknown", at, inWindow, data.Str("parentToolCallId") is not null);
                        if (inWindow)
                        {
                            agent.Add(at, ActivityKind.Left);
                        }
                        else
                        {
                            agent.Add(at, ActivityKind.CallStart, callId, SessionActivityLog.CallKindOf(data.Str("toolName")));
                            if (agentKey is null && SessionActivityLog.IsQuestionTool(data.Str("toolName")) && questionCalls.Add(callId))
                            {
                                acc.Event(SessionEventKind.Question, at);
                            }
                        }

                        break;

                    case "tool.execution_complete" when data.Str("toolCallId") is { } callId:
                        toolStarts.Remove(callId, out var start);
                        start = start.Name is null ? ("unknown", null, inWindow, false) : start;
                        if (start.InWindow)
                        {
                            agent.Add(at, ActivityKind.Left);
                            break;
                        }

                        agent.Add(at, ActivityKind.CallEnd, callId);

                        var denied = data.Get("error").Str("code") is "denied" or "rejected";
                        var succeeded = data.Bool("success") ?? true;
                        var toolDuration = start.At is { } s && at is { } e ? (long)(e - s).TotalMilliseconds : 0;
                        acc.Tool(start.Name, succeeded, toolDuration, at, !start.Child, start.At);
                        contributions?.Count(at, new CopilotCounters { ToolCalls = 1, ToolFailures = succeeded ? 0 : 1 });
                        if (denied)
                        {
                            acc.Guard(GuardKind.PermissionDenial, start.Name, at);
                            deniedCallIds.Add(callId);
                        }

                        break;

                    // Reads only toolCallId, result.kind and decisionSource. The last denial event of a tool call decides.
                    case "permission.completed" when data.Str("toolCallId") is { } permissionCallId
                        && data.Get("result").Str("kind") is { } permissionKind && PermissionDenialKinds.Contains(permissionKind):
                        var decisionSource = data.Str("decisionSource");
                        deciders[permissionCallId] = string.IsNullOrEmpty(decisionSource) ? Decider.NotRecorded
                            : decisionSource == "human_response" ? Decider.Person : Decider.Automatic;
                        break;

                    case "hook.start" when data.Str("hookInvocationId") is { } hookId:
                        hookStarts[hookId] = (at, inWindow);
                        break;

                    case "hook.end":
                        (DateTimeOffset? At, bool InWindow) hs = default;
                        if (data.Str("hookInvocationId") is { } endId)
                        {
                            hookStarts.Remove(endId, out hs);
                        }

                        if (hs.InWindow || (hs.At is null && inWindow))
                        {
                            break;
                        }

                        var hookType = data.Str("hookType") ?? "unknown";
                        var failed = data.Bool("success") == false;
                        var hookDuration = hs.At is { } hStart && at is { } hEnd ? (long)(hEnd - hStart).TotalMilliseconds : 0;
                        acc.Hook(hookType, failed, hookDuration, at, data.Str("parentToolCallId") is null);
                        var startObservation = HarnessEvidence.CopilotSessionStart(data, at, cliVersion, options.Value.HarnessPluginName);
                        if (startObservation is not null)
                        {
                            acc.HarnessObservations.Add(startObservation);
                        }

                        contributions?.Count(
                            at,
                            new CopilotCounters { Hooks = 1, HookFailures = failed ? 1 : 0 },
                            startObservation is not null);

                        if (failed)
                        {
                            acc.Guard(GuardKind.HookFailure, hookType, at);
                        }
                        else if (IsBlocking(data.Get("output")))
                        {
                            acc.Guard(GuardKind.BlockedHook, hookType, at);
                        }

                        break;

                    case "subagent.started" when !inWindow:
                        agent.Add(at, ActivityKind.Work);
                        if (data.Str("toolCallId") is { } startCall)
                        {
                            activity.SubagentStarted(startCall, data.Str("agentName"));
                        }

                        acc.Subagent(data.Str("agentName") ?? "unknown");
                        contributions?.Count(at, new CopilotCounters { SubagentInvocations = 1 });
                        contributions?.Name(at, NameKinds.Subagent, data.Str("agentName") is { Length: > 0 } subagentName ? subagentName : "unknown");
                        break;

                    case "skill.invoked" or "skill.invoked_ref" when !inWindow:
                        acc.Skill(data.Str("name") ?? "unknown");
                        var observation = HarnessEvidence.Copilot(data, at, cliVersion, options.Value.HarnessPluginName, options.Value.HarnessMarketplace);
                        if (observation is not null)
                        {
                            acc.HarnessObservations.Add(observation);
                        }

                        contributions?.Count(
                            at,
                            new CopilotCounters { SkillInvocations = 1 },
                            observation is not null);
                        contributions?.Name(at, NameKinds.Skill, data.Str("name") is { Length: > 0 } skillName ? skillName : "unknown");
                        if (data.Str("pluginName") is { Length: > 0 } pluginName)
                        {
                            contributions?.Name(at, NameKinds.Plugin, pluginName);
                        }

                        break;

                    case "session.usage_record":
                        var usage = data.Get("usage");
                        var model = usage.Str("model") ?? "unknown";
                        var tokens = ToTokens(usage);
                        if (string.IsNullOrEmpty(root.Str("agentId")) && string.IsNullOrEmpty(data.Str("agentId"))
                            && string.IsNullOrEmpty(data.Str("parentToolCallId")))
                        {
                            timeline.Usage(usage);
                        }

                        models.Add(model);
                        if (inWindow)
                        {
                            windowPending.Add(model, 1, tokens);
                        }
                        else
                        {
                            pending.Add(model, 1, tokens);
                            pendingPremium += usage.Dbl("cost");
                            pendingApiDuration += usage.Num("duration");
                            pendingRequests++;
                            acc.TokenEvent(at, tokens.Total);
                            // An event that names no model is counted on the modelless slice, not on a model of our own naming.
                            contributions?.CountUsage(at, string.IsNullOrEmpty(usage.Str("model")) ? null : model, tokens);
                        }

                        break;

                    case "session.usage_checkpoint":
                        checkpointNano = data.Dbl("totalNanoAiu");
                        break;

                    case "session.shutdown":
                        shutdownCount++;
                        shutDownAt = at ?? shutDownAt;
                        // Shutdown totals are CUMULATIVE across resumes (and sometimes repeated verbatim), so keep the maximum, never the sum.
                        premium = Math.Max(premium, data.Dbl("totalPremiumRequests"));
                        nanoAiu = Math.Max(nanoAiu, data.Dbl("totalNanoAiu"));
                        shutdownReportedPremium |= data.Get("totalPremiumRequests") is { ValueKind: JsonValueKind.Number };
                        shutdownReportedNano |= data.Get("totalNanoAiu") is { ValueKind: JsonValueKind.Number };
                        apiDuration = Math.Max(apiDuration, data.Num("totalApiDurationMs"));
                        if (data.Get("modelMetrics") is { ValueKind: JsonValueKind.Object } metrics)
                        {
                            foreach (var m in metrics.EnumerateObject())
                            {
                                JsonElement? metric = m.Value;
                                var count = metric.Get("requests").Num("count");
                                shutdown.Max(m.Name, count, ToTokens(metric.Get("usage")));
                                models.Add(m.Name);
                            }
                        }

                        var changes = data.Get("codeChanges");
                        added = Math.Max(added, changes.Num("linesAdded"));
                        removed = Math.Max(removed, changes.Num("linesRemoved"));
                        files = Math.Max(files, changes.Get("filesModified") is { ValueKind: JsonValueKind.Array } arr ? arr.GetArrayLength() : changes.Num("filesModified"));

                        windowBeforeShutdown.AddAll(windowPending);
                        windowPending = new ModelAggregate();
                        pending = new ModelAggregate();
                        pendingPremium = 0;
                        pendingApiDuration = 0;
                        pendingRequests = 0;
                        break;
                }
            }
        }

        var byModel = shutdown.Minus(windowBeforeShutdown).Merge(pending);
        var totalTokens = byModel.Entries.Aggregate(TokenUsage.Empty, (a, b) => a.Plus(b.Tokens));
        var started = acc.First is { } f && sessionStart is { } ss ? (f < ss ? f : ss) : acc.First ?? sessionStart ?? workspace.Created ?? now;
        var lastWrite = fs.File.GetLastWriteTimeUtc(eventsPath);
        var isActive = now - new DateTimeOffset(lastWrite, TimeSpan.Zero) < SessionActivity.ActiveWindow;
        DateTimeOffset? ended = isActive ? null : acc.Last;
        var effectiveEnd = ended ?? now;
        var duration = Math.Max(0, (long)(effectiveEnd - started).TotalSeconds);

        var decided = deniedCallIds.Select(id => deciders.GetValueOrDefault(id, Decider.NotRecorded)).ToList();
        var permissionDenialSplit = new PermissionDenialSplit(
            decided.Count(d => d == Decider.Person),
            decided.Count(d => d == Decider.Automatic),
            decided.Count(d => d == Decider.NotRecorded));

        var notes = new List<string>
        {
            "Hook blocks are only detected when a hook returns an explicit deny/block decision; Copilot does not log a separate hook-block event.",
            "Permission denials are tool calls that finished with error code 'denied' or 'rejected' (refused when asked).",
        };
        if (hasReportTurn)
        {
            notes.Add("Session Insights report turns are excluded from tokens, tools, hooks and turns; cost and API duration come from shutdown totals and may include them.");
        }

        CostInfo cost = shutdownCount > 0
            ? new CostInfo(premium + pendingPremium, Math.Max(nanoAiu, checkpointNano))
            : new CostInfo(pendingPremium, checkpointNano);
        CodeChangeInfo? codeChanges = shutdownCount > 0 ? new CodeChangeInfo(added, removed, files) : null;
        if (codeChanges is null)
        {
            notes.Add("Code change totals are only written by Copilot when a session shuts down.");
        }

        var title = Session.TruncateTitle(FirstNonEmpty(workspace.Name, workspace.Summary, firstUserMessage));
        var prompts = timeline.Build();
        var session = new Session
        {
            Id = group.SessionId,
            Source = SessionSource.Copilot,
            Title = title,
            Recap = Session.TruncateRecap(recap),
            RecapAt = recap is null ? null : recapAt,
            Project = LeafOf(workspace.Cwd),
            Cwd = workspace.Cwd,
            StartedAt = started,
            LastActivityAt = acc.Last is { } lastSeen && lastSeen > started ? lastSeen : started,
            EndedAt = ended,
            DurationSeconds = duration,
            Models = [.. models.OrderBy(m => m, StringComparer.Ordinal)],
            Tokens = totalTokens,
            TokensByModel = [.. byModel.Entries.OrderByDescending(m => m.Tokens.Total).Select(m => new ModelUsage(m.Model, m.Requests, m.Tokens))],
            ToolCallsSucceeded = acc.ToolsSucceeded,
            ToolCallsFailed = acc.ToolsFailed,
            Tools = acc.ToolStats(),
            HookTotal = acc.HookTotal,
            HookFailed = acc.HookFailed,
            HookTypes = acc.HookStats(),
            Guards = acc.GuardItems(),
            PermissionDenialsByDecider = permissionDenialSplit,
            SubagentTotal = acc.SubagentCount,
            SubagentTypes = acc.SubagentCounts(),
            Skills = acc.SkillCounts(),
            SkillPrompts = skillPrompts,
            Prompts = prompts,
            Events = acc.Events,
            Timing = activity.Build(prompts, shutDownAt),
            HasSkippedLines = malformedLines,
            UserTurns = acc.UserTurns,
            Interruptions = acc.Interruptions,
            AssistantTurns = acc.AssistantTurns,
            SubagentAssistantTurns = acc.SubagentAssistantTurns,
            ApiRequestCount = shutdown.Entries.Sum(e => e.Requests) + pendingRequests,
            ApiDurationMs = shutdownCount > 0 ? apiDuration + pendingApiDuration : pendingApiDuration,
            Cost = cost,
            CodeChanges = codeChanges,
            Timeline = acc.BuildTimeline(started, effectiveEnd < started ? started : effectiveEnd),
            Harness = acc.BuildHarness(),
            Notes = notes,
            LooksLikeReportFork = string.Equals(firstHumanMessage, ReportConstants.Prompt, StringComparison.OrdinalIgnoreCase),
        };

        if (contributions is null)
        {
            return new ParseResult(session, null, null);
        }

        // A row of a file that was still being written or had a skipped line never lowers a stored value (ADR-0008, "Revisions").
        var readKind = malformedLines || isActive ? ReadKind.Incomplete : ReadKind.Complete;
        var totals = shutdownCount > 0
            ? new CopilotShutdownTotals(
                shutdownReportedPremium || shutdownReportedNano,
                [.. shutdown.Entries.Select(e => e.Model)])
            : null;
        return contributions.Build(session, started, readKind, totals);
    }

    private static string? OverviewOf(string? summary)
    {
        const string open = "<overview>", close = "</overview>";
        if (summary is null)
        {
            return null;
        }

        var start = summary.IndexOf(open, StringComparison.Ordinal);
        var end = summary.IndexOf(close, StringComparison.Ordinal);
        if (start < 0 || end <= start)
        {
            return null;
        }

        var text = summary[(start + open.Length)..end].Trim();
        return text.Length == 0 ? null : text;
    }

    private static bool IsActivityOnly(string line) =>
        ActivityOnlyTypes.Any(type => line.StartsWith($"{{\"type\":\"{type}\"", StringComparison.Ordinal));

    private static bool WantsLine(string line)
    {
        const string prefix = "{\"type\":\"";
        if (!line.StartsWith(prefix, StringComparison.Ordinal))
        {
            return true;
        }

        var end = line.IndexOf('"', prefix.Length);
        return end < 0 || WantedTypes.Contains(line[prefix.Length..end]);
    }

    private static bool IsBlocking(JsonElement? output) =>
        output is { ValueKind: JsonValueKind.Object } o
        && (IsOneOf(o.Str("permissionDecision"), "deny", "block")
            || IsOneOf(o.Str("decision"), "deny", "block")
            || o.Bool("continue") == false);

    private static bool IsOneOf(string? value, params string[] candidates) =>
        value is not null && candidates.Contains(value, StringComparer.OrdinalIgnoreCase);

    private static TokenUsage ToTokens(JsonElement? usage)
    {
        var cacheRead = usage.Num("cacheReadTokens");
        var cacheWrite = usage.Num("cacheWriteTokens");
        // Copilot's inputTokens includes the cached tokens; report the non-cached part as "input".
        return new TokenUsage(Math.Max(0, usage.Num("inputTokens") - cacheRead - cacheWrite), usage.Num("outputTokens"), cacheRead, cacheWrite, usage.Num("reasoningTokens"));
    }

    private WorkspaceInfo ReadWorkspace(string? path)
    {
        if (path is null)
        {
            return new WorkspaceInfo(null, null, null, null);
        }

        try
        {
            var values = new DeserializerBuilder().Build().Deserialize<Dictionary<string, object?>>(fs.File.ReadAllText(path)) ?? [];
            string? Text(string key) => values.TryGetValue(key, out var v) ? v?.ToString() : null;
            DateTimeOffset? created = DateTimeOffset.TryParse(Text("created_at"), out var c) ? c : null;
            return new WorkspaceInfo(Text("cwd"), Text("name"), Text("summary"), created);
        }
        catch (Exception ex) when (ex is YamlDotNet.Core.YamlException or IOException)
        {
            logger.LogWarning("Could not read workspace.yaml ({ExceptionType})", ex.GetType().Name);
            return new WorkspaceInfo(null, null, null, null);
        }
    }

    internal static string? LeafOf(string? cwd) =>
        string.IsNullOrWhiteSpace(cwd) ? null : cwd.TrimEnd('\\', '/').Split('\\', '/').LastOrDefault();

    private static string? FirstNonEmpty(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    private sealed record WorkspaceInfo(string? Cwd, string? Name, string? Summary, DateTimeOffset? Created);
}



