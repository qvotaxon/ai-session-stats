using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using SessionInsights.Domain.Sessions;

namespace SessionInsights.Infrastructure.Sessions;

/// <summary>
/// Collects the timeline per prompt of one Claude Code session from the rows of its main transcript (#254). Every row is added as it is read;
/// the reader marks a row at the point where it accepts it for its own counts. Who owns a request is worked out at the end, because a row can
/// be written before the row it follows. Ids and counts only, no text.
/// </summary>
internal sealed class ClaudePromptTimeline
{
    private enum Kind
    {
        Other,
        Prompt,
        Cut,
        Request,
    }

    private sealed class Row(string? parent)
    {
        public string? Parent { get; } = parent;

        public Kind Kind { get; set; }

        public PromptEntry? Prompt { get; set; }

        public DateTimeOffset? SortAt { get; init; }

        public long? ContextTokens { get; set; }

        public bool CanHaveWaits { get; set; }

        public ToolResultRow? Results { get; set; }
    }

    // A row with tool results. Waits is 1 (a permission wait), 0 (none) or null (cannot be told).
    private sealed record ToolResultRow(int? Waits, bool NamesDecision, IReadOnlyList<string> CallIds, bool IsMainAgent, bool InReportTurn);

    private sealed class WaitCount
    {
        public int Waits { get; set; }

        public bool Unknown { get; set; }
    }

    private readonly List<Row> rows = [];
    private readonly Dictionary<string, Row> byUuid = new(StringComparer.Ordinal);
    private readonly List<PromptEntry> entries = [];
    private readonly List<DateTimeOffset> turnEnds = [];
    private Row current = new(null);
    private string? uuid;
    private DateTimeOffset? at;
    private DateTimeOffset? sortAt;

    /// <summary>Registers the next row of the main transcript; the Mark methods below speak about this row.</summary>
    /// <param name="root">The row.</param>
    /// <param name="ownTime">The row's own time.</param>
    /// <param name="orderTime">The time used for the order: its own, else that of the row before it.</param>
    public void Add(JsonElement? root, DateTimeOffset? ownTime, DateTimeOffset? orderTime)
    {
        uuid = root.Str("uuid");
        at = ownTime;
        sortAt = orderTime;
        current = new Row(root.Str("parentUuid")) { SortAt = orderTime };
        rows.Add(current);
        if (uuid is not null)
        {
            byUuid.TryAdd(uuid, current);
        }

        var type = root.Str("type");
        if ((type == "assistant" && root.Bool("isSidechain") != true) || (type == "system" && root.Str("subtype") == "turn_duration"))
        {
            TurnEnd();
        }
    }

    public void TurnEnd()
    {
        if (at is { } t)
        {
            turnEnds.Add(t);
        }
    }

    /// <param name="sentWhileWorking">The prompt was queued while the agent worked.</param>
    /// <param name="canHaveWaits">The prompt was typed in an app whose permission waits can be counted (#869).</param>
    public void Prompt(bool sentWhileWorking, bool canHaveWaits)
    {
        current.Kind = Kind.Prompt;
        current.CanHaveWaits = canHaveWaits;
        current.Prompt = new PromptEntry(sortAt, uuid, at, sentWhileWorking, isReport: false);
        entries.Add(current.Prompt);
    }

    /// <summary>A command row: what follows it in its chain belongs to no prompt.</summary>
    public void Cut() => current.Kind = Kind.Cut;

    public void Report()
    {
        Cut();
        entries.Add(new PromptEntry(sortAt, null, at, false, isReport: true));
    }

    public void Request(JsonElement? root, JsonElement? usage)
    {
        if (root.Bool("isSidechain") == true)
        {
            return;
        }

        current.Kind = Kind.Request;
        current.ContextTokens = ContextOf(usage);
    }

    /// <summary>
    /// A row with tool results, seen for the first time (docs/metrics.md, "Blocked time per prompt"). A row of the main file is the
    /// row registered last; a row of a subagent file is added with its time only.
    /// </summary>
    /// <param name="allFailed">Every one of these results is an error.</param>
    public void ToolResults(JsonElement? root, IReadOnlyList<string> callIds, bool allFailed, bool isMainFile, bool inReportTurn, DateTimeOffset? orderTime)
    {
        var source = root.Get("permissionDecision").Str("source");
        var waits = WaitsOf(root, source, allFailed);
        var row = current;
        if (!isMainFile)
        {
            row = new Row(null) { SortAt = orderTime };
            rows.Add(row);
        }

        row.Results = new ToolResultRow(
            waits,
            source is not null || waits == 1,
            callIds,
            isMainFile && root.Bool("isSidechain") != true,
            inReportTurn);
    }

    // Without a source, only a refusal or a dismissed question (the transcript writes both alike) is known to be a person's.
    private static int? WaitsOf(JsonElement? root, string? source, bool allFailed) => source switch
    {
        "user_temporary" or "user_permanent" or "user_reject" => 1,
        "config" or "hook" or "invalid_input" or "user_abort" => 0,
        not null => null,
        null when root.Get("toolDenialKind") is null => allFailed ? 0 : null,
        null => root.Str("toolDenialKind") == "user-rejected" && root.Bool("toolDenialBeforeRun") == true && root.Bool("toolDenialByPerson") == true
            ? 1
            : null,
    };

    // input + cache read + cache write; a part the row does not give, or a sum of nothing, is "not available".
    private static long? ContextOf(JsonElement? usage)
    {
        long total = 0;
        foreach (var name in (ReadOnlySpan<string>)["input_tokens", "cache_read_input_tokens", "cache_creation_input_tokens"])
        {
            if (usage.Get(name) is not { ValueKind: JsonValueKind.Number })
            {
                return null;
            }

            total += usage.Num(name);
        }

        return total > 0 ? total : null;
    }

    /// <param name="calls">Every tool call read in the session's files, by id.</param>
    public IReadOnlyList<SessionPrompt> Build(IReadOnlyDictionary<string, (string Name, DateTimeOffset? At, bool InReportTurn)> calls)
    {
        var owned = new Dictionary<PromptEntry, Row>();
        var ownerless = new HashSet<Row>();
        foreach (var request in rows)
        {
            if (request.Kind != Kind.Request)
            {
                continue;
            }

            var owner = OwnerOf(request);
            if (owner is null)
            {
                ownerless.Add(request);
            }
            else if (owner.Prompt is { } prompt && (!owned.TryGetValue(prompt, out var first) || Earlier(request, first)))
            {
                owned[prompt] = request;
            }
        }

        PromptEntry? open = null;
        var fallback = new Dictionary<PromptEntry, Row>();

        // For the permission waits: the last prompt, the command or report row that ended its part, and the count per prompt.
        Row? last = null;
        Row? ended = null;
        var counts = new Dictionary<Row, WaitCount>();
        var namesDecisions = false;

        // By time and then read order, as the prompts are indexed: a transcript can be written out of order.
        foreach (var row in rows.OrderBy(r => r.SortAt ?? DateTimeOffset.MinValue))
        {
            if (row.Kind is Kind.Prompt or Kind.Cut)
            {
                open = row.Prompt;
            }
            else if (open is not null && ownerless.Contains(row))
            {
                fallback.TryAdd(open, row);
            }

            if (row.Kind == Kind.Prompt)
            {
                last = row;
                ended = null;
                counts.Add(row, new WaitCount());
            }
            else if (row.Kind == Kind.Cut)
            {
                ended ??= row;
            }
            else if (row.Results is { } results)
            {
                // A call belongs to the report turn by the row that made it; an unknown call by its result row.
                var inReportTurn = results.CallIds.Select(id => calls.TryGetValue(id, out var c) ? c.InReportTurn : (bool?)null)
                    .FirstOrDefault(f => f is not null) ?? results.InReportTurn;
                namesDecisions |= results.NamesDecision && !inReportTurn;
                if (last is not null)
                {
                    Count(counts[last], results, calls, last.SortAt, ended);
                }
            }
        }

        if (namesDecisions)
        {
            foreach (var (row, count) in counts)
            {
                row.Prompt!.PermissionWaits = row.CanHaveWaits && !count.Unknown ? count.Waits : null;
            }
        }

        foreach (var entry in entries)
        {
            if (owned.TryGetValue(entry, out var request))
            {
                entry.ContextTokens = request.ContextTokens;
            }
            else if (fallback.TryGetValue(entry, out var near))
            {
                entry.ContextTokens = near.ContextTokens;
                entry.ContextFromFallback = near.ContextTokens is not null;
            }
        }

        return PromptTimeline.Build(entries, turnEnds);
    }

    // Adds one result row, at most one wait, to the running prompt. After a command or report row the call must certainly be
    // of the prompt's own part, else the wait can still belong to the prompt or to what followed it.
    private static void Count(
        WaitCount count,
        ToolResultRow results,
        IReadOnlyDictionary<string, (string Name, DateTimeOffset? At, bool InReportTurn)> calls,
        DateTimeOffset? promptAt,
        Row? ended)
    {
        if (results.Waits == 0)
        {
            return;
        }

        var waits = false;
        foreach (var id in results.CallIds)
        {
            if (!calls.TryGetValue(id, out var call))
            {
                // It could be a clarifying question, which is never a wait.
                count.Unknown = true;
                continue;
            }

            if (call.Name is "AskUserQuestion" or "ExitPlanMode" || (results.IsMainAgent && call.InReportTurn))
            {
                continue;
            }

            if (ended is not null && !(call.At > promptAt && call.At < ended.SortAt))
            {
                count.Unknown = true;
                continue;
            }

            if (results.Waits is null)
            {
                count.Unknown = true;
            }
            else
            {
                waits = true;
            }
        }

        if (waits)
        {
            count.Waits++;
        }
    }

    // The nearest prompt or command row up the parent chain; null when the chain ends, breaks or runs in a circle before either.
    private Row? OwnerOf(Row request)
    {
        var seen = new HashSet<Row> { request };
        var row = request;
        while (row.Parent is { } parent && byUuid.TryGetValue(parent, out var next) && seen.Add(next))
        {
            if (next.Kind is Kind.Prompt or Kind.Cut)
            {
                return next;
            }

            row = next;
        }

        return null;
    }

    // Requests are visited in read order, so only an earlier time replaces the one already found.
    private bool Earlier(Row candidate, Row found) => candidate.SortAt < found.SortAt;
}
