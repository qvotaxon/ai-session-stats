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

    public long PermissionDenials { get; init; }

    public long UserTurns { get; init; }

    public long AssistantTurns { get; init; }

    public long SubagentAssistantTurns { get; init; }

    public static CopilotCounters operator +(CopilotCounters a, CopilotCounters b) => new()
    {
        ToolCalls = a.ToolCalls + b.ToolCalls,
        ToolFailures = a.ToolFailures + b.ToolFailures,
        SkillInvocations = a.SkillInvocations + b.SkillInvocations,
        SubagentInvocations = a.SubagentInvocations + b.SubagentInvocations,
        Hooks = a.Hooks + b.Hooks,
        HookFailures = a.HookFailures + b.HookFailures,
        PermissionDenials = a.PermissionDenials + b.PermissionDenials,
        UserTurns = a.UserTurns + b.UserTurns,
        AssistantTurns = a.AssistantTurns + b.AssistantTurns,
        SubagentAssistantTurns = a.SubagentAssistantTurns + b.SubagentAssistantTurns,
    };
}

/// <summary>The cumulative totals of <c>session.shutdown</c>, the maximum over every shutdown event (a value the file did not carry is null).</summary>
internal sealed record CopilotShutdownTotals(
    double? PremiumRequests,
    double? NanoAiu,
    IReadOnlyList<(string Model, long Requests, TokenUsage Tokens)> Models);

/// <summary>
/// Collects the events a Copilot session counts and turns them into the rows of the snapshot store (ADR-0008, amendments of
/// 2026-12-19 and 2026-12-20): one slice per (session, <c>events.jsonl</c>, local day, model). Only <c>session.usage_record</c>
/// names a model; every other counter goes on the modelless slice of its day. Slice identity uses no event id. The cumulative
/// totals of <c>session.shutdown</c> are <c>session-total</c> rows that are never added to a slice. Holds counts, names and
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
        DateTimeOffset? StartedAt,
        bool Eligible,
        string? Model,
        CopilotCounters Counters,
        TokenUsage? Tokens,
        double? PremiumRequests,
        HarnessEvidenceLevel Evidence);

    private readonly List<Counted> events = [];
    private readonly List<(DateTimeOffset? At, string Kind, string Name)> nameEvents = [];

    /// <summary>A counter whose event names no model. <paramref name="startedAt"/> is the start of an event that has a duration.</summary>
    public void Count(
        DateTimeOffset? at, DateTimeOffset? startedAt, bool eligible, CopilotCounters counters, HarnessEvidenceLevel evidence = HarnessEvidenceLevel.None) =>
        events.Add(new Counted(at, startedAt, eligible, null, counters, null, null, evidence));

    /// <summary>A <c>session.usage_record</c>: tokens and its own cost on the slice of its model, or on the modelless slice when it names none.</summary>
    public void CountUsage(DateTimeOffset? at, bool eligible, string? model, TokenUsage tokens, double? premiumRequests) =>
        events.Add(new Counted(at, at, eligible, model, default, tokens, premiumRequests, HarnessEvidenceLevel.None));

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
        string? cliVersion,
        ReadKind readKind,
        IReadOnlyList<HarnessObservation> observations,
        CopilotShutdownTotals? shutdown)
    {
        DateOnly DayOf(DateTimeOffset? at) => LocalDay(at ?? started);

        var windows = new HarnessEvidence.Windows(observations);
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

            if (e.PremiumRequests is { } premium)
            {
                slice.PremiumRequests = (slice.PremiumRequests ?? 0) + premium;
            }

            slice.Harness.Add(windows.Of(e.At, e.StartedAt, e.Eligible).Version, e.Evidence);
        }

        var safeCliVersion = HarnessEvidence.Version(cliVersion);
        var rows = new List<ContributionRecord>();
        if (contributions)
        {
            foreach (var ((day, model), slice) in slices.OrderBy(s => s.Key.Day).ThenBy(s => s.Key.Model, StringComparer.Ordinal))
            {
                rows.Add(SliceRow(day, model, slice, safeCliVersion, readKind));
            }

            // A session total is kept only for a session that started at or after the watermark (ADR-0008, amendment of #544): a
            // Copilot session that straddles a Clear never brings its earlier cumulative total back.
            if (shutdown is not null && (notBefore is not { } watermark || started >= watermark))
            {
                rows.AddRange(TotalRows(shutdown, LocalDay(started), safeCliVersion, readKind));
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

    private ContributionRecord SliceRow(DateOnly day, string? model, Slice slice, string? cliVersion, ReadKind readKind)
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
            CostPremiumRequests = slice.PremiumRequests,
            CostLabel = slice.PremiumRequests is null ? null : "reported",

            // A counter is on the modelless slice; on a model slice it is not available, never 0.
            ToolCalls = modelSlice ? null : c.ToolCalls,
            ToolFailures = modelSlice ? null : c.ToolFailures,
            SkillInvocations = modelSlice ? null : c.SkillInvocations,
            SubagentInvocations = modelSlice ? null : c.SubagentInvocations,
            Hooks = modelSlice ? null : c.Hooks,
            HookFailures = modelSlice ? null : c.HookFailures,
            PermissionDenials = modelSlice ? null : c.PermissionDenials,
            UserTurns = modelSlice ? null : c.UserTurns,
            AssistantTurns = modelSlice ? null : c.AssistantTurns,
            SubagentAssistantTurns = modelSlice ? null : c.SubagentAssistantTurns,
            FileKey = ContributionId.MainFileKey,
            ProjectHash = StampedByWriter,
            SaltId = StampedByWriter,
            HarnessEvidence = slice.Harness.Evidence,
            HarnessVersion = slice.Harness.Version,
            CliVersion = cliVersion,
            ReadKind = readKind,
            SchemaVersion = SchemaVersion,
        };
    }

    private IEnumerable<ContributionRecord> TotalRows(CopilotShutdownTotals shutdown, DateOnly day, string? cliVersion, ReadKind readKind)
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
            CliVersion = cliVersion,
            ReadKind = readKind,
            SchemaVersion = SchemaVersion,
        };

        if (shutdown.PremiumRequests is { } premium)
        {
            yield return Total(SessionTotalKinds.PremiumRequests, null) with { CostPremiumRequests = premium, CostLabel = "reported" };
        }

        if (shutdown.NanoAiu is { } nano)
        {
            yield return Total(SessionTotalKinds.NanoAiu, null) with { CostNanoAiu = nano, CostLabel = "reported" };
        }

        foreach (var (model, requests, tokens) in shutdown.Models.OrderBy(m => m.Model, StringComparer.Ordinal))
        {
            yield return Total(SessionTotalKinds.Model(model), model) with
            {
                Requests = requests,
                InputTokens = tokens.Input,
                OutputTokens = tokens.Output,
                CacheReadTokens = tokens.CacheRead,
                CacheWriteTokens = tokens.CacheWrite,
                ReasoningTokens = tokens.Reasoning,
            };
        }
    }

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

        public double? PremiumRequests { get; set; }

        public SliceHarness Harness { get; } = new();
    }
}
