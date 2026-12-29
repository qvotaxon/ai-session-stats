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

    public void Prompt(bool sentWhileWorking)
    {
        current.Kind = Kind.Prompt;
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

    public IReadOnlyList<SessionPrompt> Build()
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
