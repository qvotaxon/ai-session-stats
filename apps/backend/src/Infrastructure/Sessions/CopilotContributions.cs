using System;
using System.Collections.Generic;
using System.Linq;
using SessionInsights.Application.Snapshots;
using SessionInsights.Domain.Sessions;

namespace SessionInsights.Infrastructure.Sessions;

/// <summary>The counters of one counted event, added to the modelless slice of its day.</summary>
internal readonly record struct CopilotCounters
{
    public long ToolCalls { get; init; }

    public long ToolFailures { get; init; }

    public long SkillInvocations { get; init; }

    public long SubagentInvocations { get; init; }

    public long Hooks { get; init; }

    public long HookFailures { get; init; }

    public static CopilotCounters operator +(CopilotCounters a, CopilotCounters b) => new()
    {
        ToolCalls = a.ToolCalls + b.ToolCalls,
        ToolFailures = a.ToolFailures + b.ToolFailures,
        SkillInvocations = a.SkillInvocations + b.SkillInvocations,
        SubagentInvocations = a.SubagentInvocations + b.SubagentInvocations,
        Hooks = a.Hooks + b.Hooks,
        HookFailures = a.HookFailures + b.HookFailures,
    };
}

/// <summary>
/// What the store keeps of the <c>session.shutdown</c> events: which models were used, and whether Copilot reported premium
/// requests or usage units. No figure of theirs is stored.
/// </summary>
internal sealed record CopilotShutdownTotals(bool ReportedUse, IReadOnlyList<string> Models);

/// <summary>
/// Collects the events a Copilot session counts and turns them into the rows of the snapshot store (ADR-0008, amendments of
/// 2026-12-19 and 2026-12-20): one slice per (session, <c>events.jsonl</c>, local day, model). Only <c>session.usage_record</c>
/// names a model; every other counter goes on the modelless slice of its day. Slice identity uses no event id. A model of
/// <c>session.shutdown</c> is a <c>session-total</c> row without figures. Holds counts, names and
/// dates only: no prompt, tool input, path or file name.
/// </summary>
internal sealed class CopilotContributions(string sessionId, bool contributions, bool names, TimeProvider clock, IContributionIdBuilder ids, DateTimeOffset? notBefore)
{
    private const string Source = "copilot";

    // The rows carry a salted project hash and the salt id. The salt belongs to the store, which the reader cannot reach, so the
    // writer (#551) stamps both on every row it hands to the store.
    private const string StampedByWriter = "";

    private const int SchemaVersion = 1;

    private readonly record struct Counted(
        DateTimeOffset? At,
        string? Model,
        CopilotCounters Counters,
        TokenUsage? Tokens,
        bool Evidence);

    private readonly List<Counted> events = [];
    private readonly List<(DateTimeOffset? At, string Kind, string Name)> nameEvents = [];

    /// <summary>
    /// A counted event that names no model. It creates the row of its day even when it adds no counter (a prompt or a turn), so
    /// that a session with nothing else still counts. <paramref name="evidence"/> is true when the event itself shows the harness.
    /// </summary>
    public void Count(DateTimeOffset? at, CopilotCounters counters = default, bool evidence = false) =>
        events.Add(new Counted(at, null, counters, null, evidence));

    /// <summary>A <c>session.usage_record</c>: tokens on the slice of its model, or on the modelless slice when it names none.</summary>
    public void CountUsage(DateTimeOffset? at, string? model, TokenUsage tokens) =>
        events.Add(new Counted(at, model, default, tokens, false));

    /// <summary>The name of a counted invocation. Ignored when the names are not asked for.</summary>
    public void Name(DateTimeOffset? at, string kind, string name)
    {
        if (names)
        {
            nameEvents.Add((at, kind, name));
        }
    }

    public ParseResult Build(
        Session session,
        DateTimeOffset started,
        ReadKind readKind,
        CopilotShutdownTotals? shutdown)
    {
        DateOnly DayOf(DateTimeOffset? at) => LocalDay(at ?? started);

        var slices = new Dictionary<(DateOnly Day, string? Model), Slice>();
        foreach (var e in events.Where(e => AfterWatermark(e.At)))
        {
            var key = (DayOf(e.At), e.Model);
            if (!slices.TryGetValue(key, out var slice))
            {
                slices[key] = slice = new Slice();
            }

            slice.Counters += e.Counters;
            if (e.Tokens is { } tokens)
            {
                slice.Tokens = (slice.Tokens ?? TokenUsage.Empty).Plus(tokens);
            }

            slice.HarnessUsed |= e.Evidence;
        }

        var rows = new List<ContributionRecord>();
        if (contributions)
        {
            foreach (var ((day, model), slice) in slices.OrderBy(s => s.Key.Day).ThenBy(s => s.Key.Model, StringComparer.Ordinal))
            {
                rows.Add(SliceRow(day, model, slice, readKind));
            }

            // A session total is kept only for a session that started at or after the watermark (ADR-0008, amendment of #544): a
            // Copilot session that straddles a Clear never brings its earlier cumulative total back.
            if (shutdown is not null && (notBefore is not { } watermark || started >= watermark))
            {
                var startDay = LocalDay(started);
                rows.AddRange(TotalRows(shutdown, startDay, readKind));

                // Sessions are counted over all rows. A session with reported use and nothing else on its start day keeps one row
                // there, without figures, so that it still counts on that day (#728).
                if (shutdown.ReportedUse && !rows.Any(r => r.Day == startDay))
                {
                    rows.Add(EmptyRow(startDay, readKind));
                }
            }
        }

        IReadOnlyList<NameRecord>? nameRows = null;
        if (names)
        {
            nameRows =
            [
                .. nameEvents.Where(n => AfterWatermark(n.At))
                    .GroupBy(n => (Id: SliceId(DayOf(n.At), null), n.Kind, n.Name))
                    .OrderBy(g => g.Key.Id, StringComparer.Ordinal).ThenBy(g => g.Key.Kind, StringComparer.Ordinal).ThenBy(g => g.Key.Name, StringComparer.Ordinal)
                    .Select(g => new NameRecord(g.Key.Id, g.Key.Kind, g.Key.Name, g.Count())),
            ];
        }

        // events.jsonl is the one file that is read for slices; workspace.yaml counts nothing and is not listed.
        return new ParseResult(session, contributions ? rows : null, nameRows)
        {
            FilesRead = [new FileRead(ContributionId.MainFileKey, readKind)],
        };
    }

    // Every Copilot event is its own unit (ADR-0008, amendment of #580): kept only when it records its own time, at or after the watermark.
    private bool AfterWatermark(DateTimeOffset? at) => notBefore is not { } watermark || (at is { } time && time >= watermark);

    private ContributionRecord SliceRow(DateOnly day, string? model, Slice slice, ReadKind readKind)
    {
        var c = slice.Counters;
        var modelSlice = model is not null;
        return new ContributionRecord
        {
            ContributionId = SliceId(day, model),
            Source = Source,
            SessionId = sessionId,
            Day = day,
            Model = model,
            InputTokens = slice.Tokens?.Input,
            OutputTokens = slice.Tokens?.Output,
            CacheReadTokens = slice.Tokens?.CacheRead,
            CacheWriteTokens = slice.Tokens?.CacheWrite,
            ReasoningTokens = slice.Tokens?.Reasoning,

            // A counter is on the modelless slice; on a model slice it is not available, never 0.
            ToolCalls = modelSlice ? null : c.ToolCalls,
            ToolFailures = modelSlice ? null : c.ToolFailures,
            SkillInvocations = modelSlice ? null : c.SkillInvocations,
            SubagentInvocations = modelSlice ? null : c.SubagentInvocations,
            Hooks = modelSlice ? null : c.Hooks,
            HookFailures = modelSlice ? null : c.HookFailures,
            FileKey = ContributionId.MainFileKey,
            ProjectHash = StampedByWriter,
            SaltId = StampedByWriter,
            HarnessUsed = slice.HarnessUsed,
            ReadKind = readKind,
            SchemaVersion = SchemaVersion,
        };
    }

    private IEnumerable<ContributionRecord> TotalRows(CopilotShutdownTotals shutdown, DateOnly day, ReadKind readKind)
    {
        ContributionRecord Total(string kind, string? model) => new()
        {
            ContributionId = TotalId(kind),
            Source = Source,
            SessionId = sessionId,
            Day = day,
            Model = model,
            SessionTotalKind = kind,
            ProjectHash = StampedByWriter,
            SaltId = StampedByWriter,
            ReadKind = readKind,
            SchemaVersion = SchemaVersion,
        };

        foreach (var model in shutdown.Models.Order(StringComparer.Ordinal))
        {
            yield return Total(SessionTotalKinds.Model(model), model);
        }
    }

    // A modelless slice with every measure null (not available), never 0.
    private ContributionRecord EmptyRow(DateOnly day, ReadKind readKind) => new()
    {
        ContributionId = SliceId(day, null),
        Source = Source,
        SessionId = sessionId,
        Day = day,
        FileKey = ContributionId.MainFileKey,
        ProjectHash = StampedByWriter,
        SaltId = StampedByWriter,
        ReadKind = readKind,
        SchemaVersion = SchemaVersion,
    };

    // The only two calls into the contributionId builder, so that the builder can become injectable in one place (#547).
    private string SliceId(DateOnly day, string? model) =>
        ids.ForSlice(Source, sessionId, ContributionId.MainFileKey, day, model);

    private string TotalId(string kind) => ids.ForSessionTotal(Source, sessionId, kind);

    private DateOnly LocalDay(DateTimeOffset instant) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, clock.LocalTimeZone).DateTime);

    private sealed class Slice
    {
        public CopilotCounters Counters { get; set; }

        public TokenUsage? Tokens { get; set; }

        public bool HarnessUsed { get; set; }
    }
}
