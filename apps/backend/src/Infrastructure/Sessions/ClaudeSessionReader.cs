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

namespace SessionInsights.Infrastructure.Sessions;

internal sealed class ClaudeSessionReader(
    IFileSystem fs,
    IOptions<SessionInsightsOptions> options,
    ILogger<ClaudeSessionReader> logger,
    TimeProvider clock,
    IContributionIdBuilder ids) : ISessionSourceReader
{
    private static readonly string[] IgnoredLinePrefixes =
    [
        "\"type\":\"api-request", "\"type\":\"file-history", "\"type\":\"last-prompt\"", "\"type\":\"queue-operation\"",
        "\"type\":\"mode\"", "\"type\":\"permission-mode\"", "\"type\":\"agent-setting\"", "\"type\":\"atis-latch\"",
    ];

    private static readonly TimeSpan ActiveWindow = TimeSpan.FromMinutes(5);

    public SessionSource Source => SessionSource.Claude;

    public IReadOnlyList<SessionFileGroup> Discover()
    {
        var root = options.Value.ResolveClaudeRoot();
        if (!fs.Directory.Exists(root))
        {
            return [];
        }

        var byId = new Dictionary<string, SessionFileGroup>(StringComparer.OrdinalIgnoreCase);
        foreach (var projectDir in fs.Directory.EnumerateDirectories(root))
        {
            foreach (var file in fs.Directory.EnumerateFiles(projectDir, "*.jsonl"))
            {
                var id = fs.Path.GetFileNameWithoutExtension(file);
                if (!SessionIdFormat.IsValid(id))
                {
                    continue;
                }

                var files = new List<string> { file };
                var subagents = fs.Path.Combine(projectDir, id, "subagents");
                if (fs.Directory.Exists(subagents))
                {
                    files.AddRange(fs.Directory.EnumerateFiles(subagents, "agent-*.jsonl").OrderBy(f => f, StringComparer.Ordinal));
                }

                var group = new SessionFileGroup(id, SessionFileGroup.SignatureOf(fs, files), files);
                if (!byId.TryGetValue(id, out var existing) || fs.FileInfo.New(existing.Files[0]).Length < fs.FileInfo.New(file).Length)
                {
                    byId[id] = group;
                }
            }
        }

        return [.. byId.Values];
    }

    public Session? Parse(SessionFileGroup group, DateTimeOffset now) =>
        ParseWithContributions(group, now, ParseOptions.Default)?.Session;

    public ParseResult? ParseWithContributions(SessionFileGroup group, DateTimeOffset now, ParseOptions options)
    {
        try
        {
            // Extraction of the rows is #547; until then a requested list is empty, never filled with a guess.
            return ParseCore(group, now) is { } session
                ? new ParseResult(session, options.Contributions ? [] : null, options.Names ? [] : null)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not read Claude session {SessionId}", group.SessionId);
            return null;
        }
    }

    private Session? ParseCore(SessionFileGroup group, DateTimeOffset now)
    {
        var acc = new SessionAccumulator();
        var skillPrompts = new List<SkillPrompt>();
        var messages = new Dictionary<string, (string Model, TokenUsage Tokens, DateTimeOffset? At, bool Main)>(StringComparer.Ordinal);
        var toolUses = new Dictionary<string, (string Name, DateTimeOffset? At, bool InReportTurn)>(StringComparer.Ordinal);
        var seenResults = new HashSet<string>(StringComparer.Ordinal);

        string? cwd = null, aiTitle = null, customTitle = null, recap = null, firstHuman = null, firstTitleSource = null, lastHuman = null, lastHumanEntrypoint = null;
        DateTimeOffset? recapAt = null;
        long apiDuration = 0;
        var humanTurns = 0;
        var reportTurns = new ReportTurns();
        var reportSubagentFiles = 0;
        var sessionStart = new HarnessEvidence.SessionStartRun(options.Value.HarnessPluginName);

        for (var i = 0; i < group.Files.Count; i++)
        {
            var isMainFile = i == 0;
            DateTimeOffset? firstAt = null, fileLastAt = null;
            using var stream = fs.File.OpenRead(group.Files[i]);
            foreach (var doc in JsonLines.Read(stream, WantsLine))
            {
                using (doc)
                {
                    JsonElement? root = doc.RootElement;
                    var at = root.Time("timestamp");
                    acc.Seen(at);
                    firstAt ??= at;

                    // A row without a timestamp takes the time of the row before it in the same file.
                    var rowAt = at ?? fileLastAt;
                    fileLastAt = rowAt;
                    var inReportTurn = reportTurns.Contains(isMainFile, rowAt);

                    // Any row other than a SessionStart attachment ends the run of rows that make up one session start.
                    var startsSession = isMainFile && !inReportTurn && root.Str("type") == "attachment"
                        && root.Get("attachment").Str("hookEvent") == "SessionStart";
                    if (isMainFile && !startsSession && sessionStart.End() is { } previousStart)
                    {
                        acc.HarnessObservations.Add(previousStart);
                    }

                    switch (root.Str("type"))
                    {
                        case "user":
                            if (isMainFile)
                            {
                                cwd ??= root.Str("cwd");
                            }

                            HandleUser(root, at, isMainFile, acc, toolUses, seenResults, skillPrompts, reportTurns, inReportTurn, ref firstHuman, ref firstTitleSource, ref lastHuman, ref lastHumanEntrypoint, ref humanTurns);
                            break;

                        case "assistant":
                            if (isMainFile)
                            {
                                cwd ??= root.Str("cwd");
                            }

                            HandleAssistant(root, at, isMainFile, inReportTurn, acc, messages, toolUses);
                            break;

                        case "attachment" when inReportTurn:
                        case "system" when root.Str("subtype") == "stop_hook_summary" && inReportTurn:
                            break;

                        case "attachment":
                            var attachment = root.Get("attachment");
                            if (startsSession && sessionStart.Add(attachment, at, root.Str("version")) is { } observation)
                            {
                                acc.HarnessObservations.Add(observation);
                            }

                            HandleAttachment(attachment, at, acc, isMainFile);
                            break;

                        case "system" when root.Str("subtype") == "stop_hook_summary":
                            if (root.Get("hookErrors") is { ValueKind: JsonValueKind.Array } errors)
                            {
                                foreach (var _ in errors.EnumerateArray())
                                {
                                    acc.Guard(GuardKind.HookFailure, "Stop", at);
                                }
                            }

                            if (root.Bool("preventedContinuation") == true)
                            {
                                acc.Guard(GuardKind.BlockedHook, "Stop", at);
                            }

                            break;

                        case "ai-title" when isMainFile:
                            aiTitle = root.Str("aiTitle") ?? aiTitle;
                            break;

                        case "custom-title" when isMainFile:
                            customTitle = root.Str("customTitle") ?? customTitle;
                            break;

                        case "system" when root.Str("subtype") == "away_summary" && isMainFile:
                            if (!string.IsNullOrWhiteSpace(root.Str("content")))
                            {
                                recap = root.Str("content");
                                recapAt = at;
                            }

                            break;

                        case "cost-state" when isMainFile:
                            apiDuration = root.Num("totalAPIDuration");
                            break;
                    }

                    if (isMainFile)
                    {
                        reportTurns.Seen(at);
                    }
                }
            }

            if (isMainFile && sessionStart.End() is { } last)
            {
                acc.HarnessObservations.Add(last);
            }

            if (!isMainFile && reportTurns.Contains(false, firstAt))
            {
                reportSubagentFiles++;
            }
        }

        // Claude Code leaves title-only stub files (no turns) next to resumed sessions; they are not real sessions.
        if (humanTurns == 0 && messages.Count == 0 && acc.First is null)
        {
            return null;
        }

        // A subagent transcript that started inside a report turn is left out, and so is the "unknown" subagent it would add.
        var subagentFiles = group.Files.Count - 1 - reportSubagentFiles;
        for (var extra = acc.SubagentCount; extra < subagentFiles; extra++)
        {
            acc.Subagent("unknown");
        }

        var byModel = new ModelAggregate();
        foreach (var message in messages.Values)
        {
            byModel.Add(message.Model, 1, message.Tokens);
            acc.TokenEvent(message.At, message.Tokens.Total);
        }

        var total = byModel.Entries.Aggregate(TokenUsage.Empty, (a, b) => a.Plus(b.Tokens));
        var started = acc.First ?? now;
        var lastWrite = group.Files.Select(f => fs.File.GetLastWriteTimeUtc(f)).Max();
        var isActive = now - new DateTimeOffset(lastWrite, TimeSpan.Zero) < ActiveWindow;
        DateTimeOffset? ended = isActive ? null : acc.Last;
        var effectiveEnd = ended ?? now;

        var isFork = string.Equals(firstHuman, ReportConstants.Prompt, StringComparison.OrdinalIgnoreCase)
            || (string.Equals(lastHuman, ReportConstants.Prompt, StringComparison.OrdinalIgnoreCase)
                && lastHumanEntrypoint?.StartsWith("sdk", StringComparison.OrdinalIgnoreCase) == true);

        return new Session
        {
            Id = group.SessionId,
            Source = SessionSource.Claude,
            Title = Session.TruncateTitle(FirstNonBlank(customTitle, aiTitle, firstTitleSource)),
            Recap = Session.TruncateRecap(recap),
            RecapAt = recap is null ? null : recapAt,
            Project = CopilotSessionReader.LeafOf(cwd),
            Cwd = cwd,
            StartedAt = started,
            LastActivityAt = acc.Last is { } lastSeen && lastSeen > started ? lastSeen : started,
            EndedAt = ended,
            DurationSeconds = Math.Max(0, (long)(effectiveEnd - started).TotalSeconds),
            Models = [.. byModel.Entries.Select(e => e.Model).OrderBy(m => m, StringComparer.Ordinal)],
            Tokens = total,
            TokensByModel = [.. byModel.Entries.OrderByDescending(m => m.Tokens.Total).Select(m => new ModelUsage(m.Model, m.Requests, m.Tokens))],
            ToolCallsSucceeded = acc.ToolsSucceeded,
            ToolCallsFailed = acc.ToolsFailed,
            Tools = acc.ToolStats(),
            HookTotal = acc.HookTotal,
            HookFailed = acc.HookFailed,
            HookTypes = acc.HookStats(),
            Guards = acc.GuardItems(),
            SubagentTotal = acc.SubagentCount,
            SubagentTypes = acc.SubagentCounts(),
            Skills = acc.SkillCounts(),
            SkillPrompts = skillPrompts,
            UserTurns = humanTurns,
            Interruptions = acc.Interruptions,
            AssistantTurns = messages.Values.Count(m => m.Main),
            SubagentAssistantTurns = messages.Values.Count(m => !m.Main),
            ApiRequestCount = messages.Count,
            ApiDurationMs = apiDuration,
            Cost = null,
            CodeChanges = null,
            Timeline = acc.BuildTimeline(started, effectiveEnd < started ? started : effectiveEnd),
            Harness = acc.BuildHarness(),
            Notes =
            [
                "Claude Code does not expose premium requests, AIU cost or code-change totals; those are not available for this CLI.",
                "Subagent transcripts (subagents/agent-*.jsonl) are aggregated into this session.",
                "Permission denials are user lines carrying a non-accept permission decision or a tool denial kind.",
                "Hook blocks come from blocking-error hook attachments and Stop hooks that prevented continuation.",
            ],
            LooksLikeReportFork = isFork,
        };
    }

    // The two fixed texts Claude Code writes as a user row when the user interrupts, matched exactly.
    private const string InterruptedByUser = "[Request interrupted by user]";
    private const string InterruptedForToolUse = "[Request interrupted by user for tool use]";

    // A prompt opened from an editor starts with a text block of IDE context (<ide_opened_file>, <ide_selection>: file paths,
    // selected code) before the typed text. The typed prompt is the first non-blank text block that is not such a block; a
    // message that holds only IDE or blank blocks keeps its first block.
    private static string? TypedText(JsonElement blocks)
    {
        string? first = null;
        foreach (var block in blocks.EnumerateArray())
        {
            JsonElement? b = block;
            if (b.Str("type") != "text" || b.Str("text") is not { } text)
            {
                continue;
            }

            first ??= text;
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            if (!IsIdeContextBlock(text))
            {
                return text;
            }
        }

        return first;
    }

    // The full shape of an IDE context block, after trimming: <ide_name> ... </ide_name>, lower-case name of letters and
    // underscores, the closing tag equal to the opening tag and at the end. A prefix alone is not enough, so a typed prompt
    // that starts with <ide_note> and never closes it is kept. Known limitation: a typed block of exactly this shape reads as IDE
    // context. Written as string checks, not a backreference Regex, so a long block cannot time out.
    private static bool IsIdeContextBlock(string text)
    {
        const string prefix = "ide_";
        var t = text.Trim();
        var open = t.IndexOf('>');
        if (open < prefix.Length + 2 || t[0] != '<')
        {
            return false;
        }

        var name = t.AsSpan(1, open - 1);
        if (!name.StartsWith(prefix, StringComparison.Ordinal) || name.Length == prefix.Length)
        {
            return false;
        }

        foreach (var c in name)
        {
            if (c is not ((>= 'a' and <= 'z') or '_'))
            {
                return false;
            }
        }

        var close = $"</{name}>";
        return t.EndsWith(close, StringComparison.Ordinal);
    }

    private static string? TitleSourceOf(string text) => Session.CleanTitle(text) is null ? null : text;

    private static void HandleUser(
        JsonElement? root,
        DateTimeOffset? at,
        bool isMainFile,
        SessionAccumulator acc,
        Dictionary<string, (string Name, DateTimeOffset? At, bool InReportTurn)> toolUses,
        HashSet<string> seenResults,
        List<SkillPrompt> skillPrompts,
        ReportTurns reportTurns,
        bool inReportTurn,
        ref string? firstHuman,
        ref string? firstTitleSource,
        ref string? lastHuman,
        ref string? lastHumanEntrypoint,
        ref int humanTurns)
    {
        var message = root.Get("message");
        var content = message.Get("content");
        string? toolNameForDenial = null;
        var hasToolResult = false;

        // A tool call belongs to the report turn when the row that started it did, as for Copilot (decided by the start of the
        // call). A result whose start is unknown falls back to the result row.
        bool? toolInReportTurn = null;

        if (content is { ValueKind: JsonValueKind.Array } blocks)
        {
            foreach (var block in blocks.EnumerateArray())
            {
                JsonElement? b = block;
                if (b.Str("type") != "tool_result" || b.Str("tool_use_id") is not { } id)
                {
                    continue;
                }

                hasToolResult = true;
                if (!seenResults.Add(id))
                {
                    continue;
                }

                toolUses.TryGetValue(id, out var use);
                var name = use.Name ?? "unknown";
                toolNameForDenial ??= name;
                var callInReportTurn = use.Name is null ? inReportTurn : use.InReportTurn;
                toolInReportTurn ??= callInReportTurn;
                var duration = use.At is { } s && at is { } e ? (long)(e - s).TotalMilliseconds : 0;
                if (!callInReportTurn)
                {
                    acc.Tool(name, b.Bool("is_error") != true, duration, at, isMainFile, use.At);
                }
            }
        }

        var decision = root.Get("permissionDecision").Str("decision");
        if (!(toolInReportTurn ?? inReportTurn) && ((decision is not null && !decision.Equals("accept", StringComparison.OrdinalIgnoreCase)) || root.Get("toolDenialKind") is not null))
        {
            acc.Guard(GuardKind.PermissionDenial, toolNameForDenial ?? "unknown", at);
        }

        if (!isMainFile || hasToolResult || root.Bool("isMeta") == true || root.Get("sourceToolUseID") is not null)
        {
            return;
        }

        var origin = root.Get("origin").Str("kind");
        if (origin is not null && origin != "human")
        {
            return;
        }

        var text = content switch
        {
            { ValueKind: JsonValueKind.String } s => s.GetString(),
            { ValueKind: JsonValueKind.Array } a => TypedText(a),
            _ => null,
        };
        if (text is null)
        {
            return;
        }

        text = text.Trim();
        if (text is InterruptedByUser or InterruptedForToolUse)
        {
            // Subagent files returned above, so only main-transcript interruptions count, and none inside a report turn.
            if (!inReportTurn)
            {
                acc.Interruptions++;
            }

            return;
        }

        if (root.Bool("isCompactSummary") == true)
        {
            return;
        }

        // Command (<command-), local-command output and bash-mode (<bash-) rows are not prompts the user wrote for the model.
        // They still feed the title source: a leading slash command or bash-mode row can name a session that has no custom or AI
        // title, while local command output is stripped by CleanTitle and names nothing.
        if (text.StartsWith("<command-", StringComparison.Ordinal)
            || text.StartsWith("<local-command-", StringComparison.Ordinal)
            || text.StartsWith("<bash-", StringComparison.Ordinal))
        {
            firstTitleSource ??= TitleSourceOf(text);
            return;
        }

        firstHuman ??= text;
        firstTitleSource ??= TitleSourceOf(text);
        lastHuman = text;
        lastHumanEntrypoint = root.Str("entrypoint");

        // A report turn starts at the report prompt and ends at the next human prompt. The rows of the turn are left out of the
        // counts (see ReportTurns), as the Copilot reader does for its report turn.
        if (string.Equals(text, ReportConstants.Prompt, StringComparison.OrdinalIgnoreCase))
        {
            reportTurns.Open(at);
        }
        else
        {
            reportTurns.Close(at);
            humanTurns++;
            skillPrompts.Add(new SkillPrompt(text, at));
        }
    }

    // The report turns of the main transcript. Main-transcript rows are inside a turn while it is open; subagent rows have no
    // marker of their own, so they are inside when their timestamp lies in the time window of a turn (start inclusive, end
    // exclusive, open-ended when the report is the last turn). The main transcript is read first, so the windows are known.
    // A report prompt or next human prompt without a timestamp takes the last timestamp seen before it in the main transcript:
    // the window then starts just after it, or ends just after it, so every row with a known time still lies on the right side.
    private sealed class ReportTurns
    {
        private readonly List<Window> windows = [];
        private Window? current;
        private bool isOpen;
        private DateTimeOffset? lastSeen;

        public void Seen(DateTimeOffset? at) => lastSeen = at ?? lastSeen;

        public void Open(DateTimeOffset? at)
        {
            Close(at);
            isOpen = true;
            current = new Window(at ?? lastSeen?.AddTicks(1) ?? DateTimeOffset.MinValue);
            windows.Add(current);
        }

        public void Close(DateTimeOffset? at)
        {
            isOpen = false;
            if (current is not null)
            {
                current.End = at ?? lastSeen?.AddTicks(1) ?? current.Start;
            }

            current = null;
        }

        public bool Contains(bool isMainFile, DateTimeOffset? at) =>
            isMainFile
                ? isOpen
                : at is { } t && windows.Exists(w => t >= w.Start && (w.End is null || t < w.End));

        private sealed class Window(DateTimeOffset start)
        {
            public DateTimeOffset Start { get; } = start;

            public DateTimeOffset? End { get; set; }
        }
    }

    private static void HandleAssistant(
        JsonElement? root,
        DateTimeOffset? at,
        bool isMainFile,
        bool inReportTurn,
        SessionAccumulator acc,
        Dictionary<string, (string Model, TokenUsage Tokens, DateTimeOffset? At, bool Main)> messages,
        Dictionary<string, (string Name, DateTimeOffset? At, bool InReportTurn)> toolUses)
    {
        var message = root.Get("message");
        var model = message.Str("model");
        var id = message.Str("id");
        var usage = message.Get("usage");

        if (id is not null && model is not null && model != "<synthetic>" && root.Bool("isApiErrorMessage") != true && usage is not null && !inReportTurn)
        {
            var tokens = new TokenUsage(
                usage.Num("input_tokens"),
                usage.Num("output_tokens"),
                usage.Num("cache_read_input_tokens"),
                usage.Num("cache_creation_input_tokens"),
                usage.Get("output_tokens_details").Num("thinking_tokens"));
            if (!messages.TryGetValue(id, out var existing) || existing.Tokens.Total <= tokens.Total)
            {
                messages[id] = (model, tokens, at, isMainFile);
            }
        }

        if (message.Get("content") is not { ValueKind: JsonValueKind.Array } blocks)
        {
            return;
        }

        foreach (var block in blocks.EnumerateArray())
        {
            JsonElement? b = block;
            if (b.Str("type") != "tool_use" || b.Str("id") is not { } toolId || b.Str("name") is not { } name)
            {
                continue;
            }

            // The use is always registered, with the report turn flag of the row that made it, so its result is counted by that flag.
            if (!toolUses.TryAdd(toolId, (name, at, inReportTurn)) || inReportTurn)
            {
                continue;
            }

            if (name is "Agent" or "Task")
            {
                acc.Subagent(b.Get("input").Str("subagent_type") ?? "unknown");
            }
            else if (name == "Skill")
            {
                acc.Skill(b.Get("input").Str("skill") ?? "unknown");
            }
        }
    }

    private static void HandleAttachment(JsonElement? attachment, DateTimeOffset? at, SessionAccumulator acc, bool isMainFile)
    {
        var type = attachment.Str("type");
        if (type is null || !type.StartsWith("hook_", StringComparison.Ordinal))
        {
            return;
        }

        var hookEvent = attachment.Str("hookEvent") ?? "unknown";
        var name = attachment.Str("hookName") ?? hookEvent;
        var durationValue = attachment.Get("durationMs");
        long? duration = durationValue is { ValueKind: JsonValueKind.Number } value
            ? value.TryGetInt64(out var milliseconds) ? milliseconds : (long)value.GetDouble()
            : null;

        switch (type)
        {
            case "hook_success":
                var exit = attachment.Get("exitCode") is { } e ? (e.ValueKind == JsonValueKind.String ? e.GetString() : e.ToString()) : "0";
                var failed = exit is not null and not "0";
                acc.Hook(hookEvent, failed, duration, at, isMainFile);
                if (failed)
                {
                    acc.Guard(GuardKind.HookFailure, name, at);
                }

                break;
            case "hook_blocking_error" or "hook_stopped_continuation":
                acc.Hook(hookEvent, true, duration, at, isMainFile);
                acc.Guard(GuardKind.BlockedHook, name, at);
                break;
            case "hook_non_blocking_error" or "hook_error_during_execution" or "hook_cancelled":
                acc.Hook(hookEvent, true, duration, at, isMainFile);
                acc.Guard(GuardKind.HookFailure, name, at);
                break;
        }
    }

    private static string? FirstNonBlank(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    private static bool WantsLine(string line)
    {
        foreach (var prefix in IgnoredLinePrefixes)
        {
            if (line.Contains(prefix, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}
