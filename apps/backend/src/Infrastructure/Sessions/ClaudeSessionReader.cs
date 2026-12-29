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
    IContributionIdBuilder ids,
    SessionLinkGuard? guard = null) : ISessionSourceReader
{
    private readonly SessionLinkGuard links = guard ?? SessionLinkGuard.OnDisk(fs);
    private int lastSkipped;

    private static readonly string[] IgnoredLinePrefixes =
    [
        "\"type\":\"api-request", "\"type\":\"file-history", "\"type\":\"last-prompt\"", "\"type\":\"queue-operation\"",
        "\"type\":\"mode\"", "\"type\":\"permission-mode\"", "\"type\":\"agent-setting\"", "\"type\":\"atis-latch\"",
    ];

    public SessionSource Source => SessionSource.Claude;

    public IReadOnlyList<SessionFileGroup> Discover()
    {
        var root = options.Value.ResolveClaudeRoot();
        if (!fs.Directory.Exists(root))
        {
            return [];
        }

        var byId = new Dictionary<string, SessionFileGroup>(StringComparer.OrdinalIgnoreCase);
        var folderCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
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

        foreach (var projectDir in ReadRoot(root).Where(Allowed))
        {
            foreach (var file in fs.Directory.EnumerateFiles(projectDir, "*.jsonl"))
            {
                var id = fs.Path.GetFileNameWithoutExtension(file);
                if (!SessionIdFormat.IsValid(id) || !Allowed(file))
                {
                    continue;
                }

                var files = new List<string> { file };
                var sessionDir = fs.Path.Combine(projectDir, id);
                var subagents = fs.Path.Combine(sessionDir, "subagents");
                if (Allowed(sessionDir) && Allowed(subagents) && fs.Directory.Exists(subagents))
                {
                    files.AddRange(fs.Directory.EnumerateFiles(subagents, "agent-*.jsonl").Where(Allowed).OrderBy(f => f, StringComparer.Ordinal));
                }

                folderCount[id] = folderCount.GetValueOrDefault(id) + 1;
                var group = new SessionFileGroup(id, SessionFileGroup.SignatureOf(fs, files), files);
                if (!byId.TryGetValue(id, out var existing) || fs.FileInfo.New(existing.Files[0]).Length < fs.FileInfo.New(file).Length)
                {
                    byId[id] = group;
                }
            }
        }

        ReportSkipped(skipped);
        return [.. byId.Values.Select(g => g with { FolderCount = folderCount[g.SessionId] })];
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
            logger.LogWarning("Could not read the Claude session folder ({ExceptionType})", ex.GetType().Name);
            return [];
        }
    }

    // Only a count, never a path, and only when it changes: discovery runs at every index refresh.
    private void ReportSkipped(int skipped)
    {
        if (skipped != lastSkipped && skipped > 0)
        {
            logger.LogWarning("Skipped {SkippedCount} linked entries below the Claude session folder", skipped);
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
            logger.LogWarning("Could not read Claude session {SessionId} ({ExceptionType})", group.SessionId, ex.GetType().Name);
            return null;
        }
    }

    /// <summary>
    /// The files of a session in the one order every figure uses (ADR-0008, amendment of #580): the main transcript first, then
    /// the others by ordinal order of their names relative to the session folder, whatever the order of the list. The main
    /// transcript is the file named after the session; a list that has none keeps its first file as the main one.
    /// </summary>
    internal static IReadOnlyList<(string Path, string? Relative, bool IsMain)> ReadOrder(SessionFileGroup group)
    {
        var all = group.Files.Select(f => (Path: f, Relative: RelativeName(group.SessionId, f))).ToList();
        var main = all.FindIndex(f => f.Relative is null);
        if (main < 0)
        {
            main = 0;
        }

        var mainFile = all[main];
        var others = all.Where((_, i) => i != main).OrderBy(f => f.Relative ?? f.Path, StringComparer.Ordinal);
        return [(mainFile.Path, null, true), .. others.Select(f => (f.Path, f.Relative ?? f.Path, false))];
    }

    // The name of a file relative to the session's folder (<sessionId>/), with / as separator; null for the main transcript, which
    // is not inside that folder. A file outside such a folder that is not the main transcript keeps its own name.
    private static string? RelativeName(string sessionId, string path)
    {
        var parts = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var i = parts.Length - 2; i >= 0; i--)
        {
            if (string.Equals(parts[i], sessionId, StringComparison.OrdinalIgnoreCase))
            {
                return string.Join('/', parts[(i + 1)..]);
            }
        }

        return parts.Length > 0 && string.Equals(parts[^1], sessionId + ".jsonl", StringComparison.OrdinalIgnoreCase) ? null : parts.LastOrDefault() ?? path;
    }

    private ParseResult? ParseCore(SessionFileGroup group, DateTimeOffset now, ParseOptions parse)
    {
        var collector = parse.Contributions || parse.Names
            ? new ClaudeContributions(group.SessionId, parse.Contributions, parse.Names, clock, ids, parse.NotBefore)
            : null;
        var malformedLine = false;
        var order = ReadOrder(group);
        var acc = new SessionAccumulator();
        var skillPrompts = new List<SkillPrompt>();
        var timeline = new ClaudePromptTimeline();
        var activity = new SessionActivityLog();
        var messages = new Dictionary<string, (string Model, TokenUsage Tokens, DateTimeOffset? At, bool Main)>(StringComparer.Ordinal);
        var toolUses = new Dictionary<string, (string Name, DateTimeOffset? At, bool InReportTurn)>(StringComparer.Ordinal);
        var seenResults = new HashSet<string>(StringComparer.Ordinal);

        // Row uuids of the permission denials counted so far, in memory only: a row copied into a second file of the session counts once.
        var seenDenialRows = new HashSet<string>(StringComparer.Ordinal);

        string? cwd = null, aiTitle = null, customTitle = null, recap = null, firstHuman = null, firstTitleSource = null, lastHuman = null, lastHumanEntrypoint = null;
        DateTimeOffset? recapAt = null;
        long apiDuration = 0;
        var humanTurns = 0;
        var reportTurns = new ReportTurns();
        var reportSubagentFiles = 0;
        var sessionStart = new HarnessEvidence.SessionStartRun(options.Value.HarnessPluginName);

        for (var i = 0; i < order.Count; i++)
        {
            var isMainFile = order[i].IsMain;
            var agentId = isMainFile ? null : SubagentIdOf(order[i].Path);
            var fileIndex = collector?.AddFile(isMainFile, order[i].Relative) ?? i;
            DateTimeOffset? firstAt = null, fileLastAt = null;
            using var stream = fs.File.OpenRead(order[i].Path);
            foreach (var doc in JsonLines.Read(stream, WantsLine, () => malformedLine = true))
            {
                using (doc)
                {
                    JsonElement? root = doc.RootElement;
                    var at = root.Time("timestamp");
                    acc.Seen(at);
                    collector?.Seen(fileIndex, at);
                    firstAt ??= at;

                    // A row without a timestamp takes the time of the row before it in the same file.
                    var rowAt = at ?? fileLastAt;
                    fileLastAt = rowAt;
                    var row = new ClaudeRow(fileIndex, at, rowAt);
                    var inReportTurn = reportTurns.Contains(isMainFile, rowAt);
                    if (isMainFile)
                    {
                        timeline.Add(root, at, rowAt);
                    }

                    // Old transcripts hold subagent rows in the main file; they say nothing about the main agent.
                    var agent = agentId is not null ? activity.Subagent(agentId)
                        : root.Bool("isSidechain") == true ? null : activity.Main;
                    if (root.Str("type") is "user" or "assistant")
                    {
                        if (root.Get("toolUseResult").Str("agentId") is { } startedAgent && ResultCallId(root) is { } startCall)
                        {
                            activity.StartedByCall(startedAgent, startCall);
                        }

                        if (inReportTurn)
                        {
                            // The prompt that ends the report turn adds its own event after this mark.
                            agent?.Add(at, ActivityKind.Left);
                        }
                    }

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

                            HandleUser(root, at, isMainFile, acc, toolUses, seenResults, seenDenialRows, skillPrompts, reportTurns, inReportTurn, collector, row, timeline, agent, ref firstHuman, ref firstTitleSource, ref lastHuman, ref lastHumanEntrypoint, ref humanTurns);
                            break;

                        case "assistant":
                            if (isMainFile)
                            {
                                cwd ??= root.Str("cwd");
                            }

                            HandleAssistant(root, at, isMainFile, inReportTurn, acc, messages, toolUses, collector, row, timeline);
                            if (!inReportTurn && agent is not null)
                            {
                                RecordAssistant(root, at, agent, activity);
                            }

                            break;

                        case "system" when root.Str("subtype") == "turn_duration" && isMainFile && !inReportTurn:
                            activity.Main.Add(at, ActivityKind.TurnEnd);
                            break;

                        case "system" when root.Str("subtype") == "compact_boundary" && isMainFile && !inReportTurn && root.Bool("isSidechain") != true:
                            acc.Event(SessionEventKind.Compaction, at);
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

                            HandleAttachment(attachment, at, acc, isMainFile, collector, row);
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
        var paddedSubagents = Math.Max(0, subagentFiles - acc.SubagentCount);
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
        var isActive = now - new DateTimeOffset(lastWrite, TimeSpan.Zero) < SessionActivity.ActiveWindow;
        DateTimeOffset? ended = isActive ? null : acc.Last;
        var effectiveEnd = ended ?? now;

        var isFork = string.Equals(firstHuman, ReportConstants.Prompt, StringComparison.OrdinalIgnoreCase)
            || (string.Equals(lastHuman, ReportConstants.Prompt, StringComparison.OrdinalIgnoreCase)
                && lastHumanEntrypoint?.StartsWith("sdk", StringComparison.OrdinalIgnoreCase) == true);

        var prompts = timeline.Build(toolUses);
        var session = new Session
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
            Prompts = prompts,
            Events = acc.Events,
            Timing = activity.Build(prompts, shutDownAt: null),
            HasSkippedLines = malformedLine,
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

        // One value per session, as the live active-session check: a malformed line in any file, or any file written lately.
        var readKind = malformedLine || isActive ? ReadKind.Incomplete : ReadKind.Complete;
        return collector is null
            ? new ParseResult(session, null, null)
            : collector.Build(session, readKind, acc.HarnessObservations, paddedSubagents);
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
        HashSet<string> seenDenialRows,
        List<SkillPrompt> skillPrompts,
        ReportTurns reportTurns,
        bool inReportTurn,
        ClaudeContributions? collector,
        ClaudeRow row,
        ClaudePromptTimeline timeline,
        AgentActivity? agent,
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

        // The calls whose result this row holds for the first time.
        var newResults = new List<string>();
        var newResultsAllFailed = true;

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
                if (!(toolUses.TryGetValue(id, out var started) ? started.InReportTurn : inReportTurn))
                {
                    agent?.Add(at, ActivityKind.CallEnd, id);
                }

                if (!seenResults.Add(id))
                {
                    collector?.ToolResultAgain(row, id);
                    continue;
                }

                newResults.Add(id);
                newResultsAllFailed &= b.Bool("is_error") == true;
                toolUses.TryGetValue(id, out var use);
                var name = use.Name ?? "unknown";
                toolNameForDenial ??= name;
                var callInReportTurn = use.Name is null ? inReportTurn : use.InReportTurn;
                toolInReportTurn ??= callInReportTurn;
                var duration = use.At is { } s && at is { } e ? (long)(e - s).TotalMilliseconds : 0;
                if (!callInReportTurn)
                {
                    acc.Tool(name, b.Bool("is_error") != true, duration, at, isMainFile, use.At);
                    collector?.ToolResult(row, id, b.Bool("is_error") == true, use.At, isMainFile);
                }
            }
        }

        if (newResults.Count > 0)
        {
            timeline.ToolResults(root, newResults, newResultsAllFailed, isMainFile, inReportTurn, row.Inherited);
        }

        var decision = root.Get("permissionDecision").Str("decision");
        if (!(toolInReportTurn ?? inReportTurn)
            && ((decision is not null && !decision.Equals("accept", StringComparison.OrdinalIgnoreCase)) || root.Get("toolDenialKind") is not null)
            && (root.Str("uuid") is not { } rowId || seenDenialRows.Add(rowId)))
        {
            acc.Guard(GuardKind.PermissionDenial, toolNameForDenial ?? "unknown", at);
            collector?.PermissionDenial(row, isMainFile);
        }

        var injected = root.Bool("isMeta") == true || root.Get("sourceToolUseID") is not null;
        if (!isMainFile || hasToolResult)
        {
            // The first row of a subagent is its task.
            if (!isMainFile && !hasToolResult && !injected && !inReportTurn)
            {
                agent?.Add(at, ActivityKind.Work);
            }

            return;
        }

        var origin = root.Get("origin").Str("kind");
        if (origin is not null && origin != "human")
        {
            // A message from another agent or a finished background task.
            if (!inReportTurn)
            {
                agent?.Add(at, ActivityKind.Work);
            }

            return;
        }

        if (injected)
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
                acc.Event(SessionEventKind.Interruption, at);
                agent?.Add(at, ActivityKind.Work);
                agent?.Add(at, ActivityKind.Abort);
            }

            timeline.TurnEnd();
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
            timeline.Cut();
            if (!inReportTurn)
            {
                agent?.Add(at, ActivityKind.Command);
            }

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
            timeline.Report();
            agent?.Add(at, ActivityKind.Left);
        }
        else
        {
            reportTurns.Close(at);
            humanTurns++;
            // The desktop app marks a typed prompt "sdk"; any other app has to say it is the terminal and not a script (#869).
            var entrypoint = root.Str("entrypoint");
            timeline.Prompt(
                root.Str("promptSource") == "queued",
                entrypoint == "claude-desktop" || (entrypoint == "cli" && root.Str("promptSource") is { } promptSource && promptSource != "sdk"));
            agent?.Add(at, root.Str("promptSource") == "queued" ? ActivityKind.QueuedPrompt : ActivityKind.Prompt);
            collector?.UserTurn(row, isMainFile);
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
        Dictionary<string, (string Name, DateTimeOffset? At, bool InReportTurn)> toolUses,
        ClaudeContributions? collector,
        ClaudeRow row,
        ClaudePromptTimeline timeline)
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

            if (isMainFile)
            {
                timeline.Request(root, usage);
            }

            // Reasoning is stored only where the row carries the detail; an absent field reads as 0 in the live figures.
            collector?.Message(row, id, model, tokens, isMainFile, usage.Get("output_tokens_details").Get("thinking_tokens") is not null);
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

            var kind = name is "Agent" or "Task" ? NameKinds.Subagent : name == "Skill" ? NameKinds.Skill : null;
            var invocationName = kind is null ? null : b.Get("input").Str(kind == NameKinds.Skill ? "skill" : "subagent_type") ?? "unknown";
            collector?.ToolUse(row, toolId, model is null or "<synthetic>" ? null : model, inReportTurn, isMainFile, kind, invocationName);

            // The use is always registered, with the report turn flag of the row that made it, so its result is counted by that flag.
            if (!toolUses.TryAdd(toolId, (name, at, inReportTurn)) || inReportTurn)
            {
                continue;
            }

            if (SessionActivityLog.IsQuestionTool(name) && isMainFile && root.Bool("isSidechain") != true)
            {
                acc.Event(SessionEventKind.Question, at);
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

    // One answer is several rows. Only a row whose answer does not ask for a tool ends the turn.
    private static void RecordAssistant(JsonElement? root, DateTimeOffset? at, AgentActivity agent, SessionActivityLog activity)
    {
        var message = root.Get("message");
        var answerId = message.Str("id");
        if (answerId is not null)
        {
            agent.Continue(answerId);
        }

        agent.Add(at, ActivityKind.Work);
        if (message.Get("content") is { ValueKind: JsonValueKind.Array } blocks)
        {
            foreach (var block in blocks.EnumerateArray())
            {
                JsonElement? b = block;
                if (b.Str("type") != "tool_use" || b.Str("id") is not { } id)
                {
                    continue;
                }

                var kind = SessionActivityLog.CallKindOf(b.Str("name"));
                agent.Add(at, ActivityKind.CallStart, id, kind);
                if (kind == CallKind.Subagent && b.Get("input").Str("subagent_type") is { } type)
                {
                    activity.TypeOfCall(id, type);
                }
            }
        }

        if (message.Str("stop_reason") != "tool_use")
        {
            agent.Add(at, ActivityKind.TurnEnd, answerId);
        }
    }

    private static string? ResultCallId(JsonElement? root)
    {
        if (root.Get("message").Get("content") is { ValueKind: JsonValueKind.Array } blocks)
        {
            foreach (var block in blocks.EnumerateArray())
            {
                JsonElement? b = block;
                if (b.Str("type") == "tool_result")
                {
                    return b.Str("tool_use_id");
                }
            }
        }

        return null;
    }

    // agent-<id>.jsonl
    private string SubagentIdOf(string path)
    {
        var name = fs.Path.GetFileNameWithoutExtension(path);
        return name.StartsWith("agent-", StringComparison.Ordinal) ? name["agent-".Length..] : name;
    }

    private static void HandleAttachment(JsonElement? attachment, DateTimeOffset? at, SessionAccumulator acc, bool isMainFile, ClaudeContributions? collector, ClaudeRow row)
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
                collector?.Hook(row, failed, isMainFile, SessionAccumulator.HookStartedAt(at, duration), hookEvent);
                if (failed)
                {
                    acc.Guard(GuardKind.HookFailure, name, at);
                }

                break;
            case "hook_blocking_error" or "hook_stopped_continuation":
                // A block is a hook that did what it is for, so the live and the stored figures count a run and no failure.
                acc.Hook(hookEvent, false, duration, at, isMainFile);
                collector?.Hook(row, false, isMainFile, SessionAccumulator.HookStartedAt(at, duration), hookEvent);
                acc.Guard(GuardKind.BlockedHook, name, at);
                break;
            case "hook_non_blocking_error" or "hook_error_during_execution" or "hook_cancelled":
                acc.Hook(hookEvent, true, duration, at, isMainFile);
                collector?.Hook(row, true, isMainFile, SessionAccumulator.HookStartedAt(at, duration), hookEvent);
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
