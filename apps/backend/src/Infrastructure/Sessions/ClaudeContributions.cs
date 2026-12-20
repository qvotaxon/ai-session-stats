using System;
using System.Collections.Generic;
using System.Linq;
using SessionInsights.Application.Snapshots;
using SessionInsights.Domain.Sessions;

namespace SessionInsights.Infrastructure.Sessions;

/// <summary>
/// One transcript row as the collector needs it: the file it is in (index in read order), the time it records itself
/// (<see cref="Own"/>, null when it records none or an unreadable one) and the time the live reader gives it
/// (<see cref="Inherited"/>: its own, else that of the row before it in the file).
/// </summary>
internal readonly record struct ClaudeRow(int File, DateTimeOffset? Own, DateTimeOffset? Inherited, string? CliVersion = null);

/// <summary>
/// Collects what a Claude Code session counts, at the lines where <see cref="ClaudeSessionReader"/> counts it, and turns it into
/// the rows of the snapshot store (ADR-0008, amendments of 2026-12-19, 2026-12-20 and #580): one slice per (session, transcript
/// file, local day, model). Every counter is counted once, on the slice the live <c>Session</c> takes it from. Holds counts,
/// names and dates only: no prompt, tool input, path or file name (the file key is a hash).
/// </summary>
internal sealed class ClaudeContributions(
    string sessionId, bool contributions, bool names, TimeProvider clock, IContributionIdBuilder ids, DateTimeOffset? notBefore)
{
    private const string Source = "claude";

    // The rows carry a salted project hash and the salt id. The salt belongs to the store, which the reader cannot reach, so the
    // writer (#551) stamps both on every row it hands to the store.
    private const string StampedByWriter = "";

    private const int SchemaVersion = 1;

    private sealed class FileMeta(bool isMain, string fileKey)
    {
        public bool IsMain { get; } = isMain;

        public string FileKey { get; } = fileKey;

        /// <summary>The first row that records a time, in read order.</summary>
        public DateTimeOffset? FirstOwn { get; set; }

        /// <summary>The earliest time recorded in the file.</summary>
        public DateTimeOffset? MinOwn { get; set; }
    }

    private sealed class MessageUnit
    {
        public ClaudeRow Kept { get; set; }

        public string Model { get; set; } = "";

        public TokenUsage Tokens { get; set; } = TokenUsage.Empty;

        public bool Main { get; set; }

        /// <summary>Whether the kept revision carried the reasoning detail (<c>thinking_tokens</c>); without it reasoning is not available, not 0.</summary>
        public bool HasReasoning { get; set; }

        public List<ClaudeRow> Rows { get; } = [];
    }

    private sealed record Call(ClaudeRow Row, bool Failed, DateTimeOffset? StartedAt, string? Model, bool Main, List<ClaudeRow> Rows);

    private sealed record Invocation(ClaudeRow Row, string Kind, string Name, string? Model, bool Main, List<ClaudeRow> Rows);

    private readonly record struct Turn(ClaudeRow Row, bool Main);

    private readonly record struct HookRun(ClaudeRow Row, bool Failed, bool Main, DateTimeOffset? StartedAt, bool IsSessionStart);

    private readonly List<FileMeta> files = [];
    private readonly Dictionary<string, MessageUnit> messages = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> uses = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Invocation> invocations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Call> calls = new(StringComparer.Ordinal);
    private readonly List<Turn> userTurns = [];
    private readonly List<Turn> denials = [];
    private readonly List<HookRun> hooks = [];

    /// <summary>Registers the next transcript in read order. <paramref name="relativeName"/> is null for the main transcript.</summary>
    public int AddFile(bool isMain, string? relativeName)
    {
        files.Add(new FileMeta(isMain, ids.FileKey(isMain ? null : relativeName)));
        return files.Count - 1;
    }

    public void Seen(int file, DateTimeOffset? at)
    {
        if (at is not { } time)
        {
            return;
        }

        var meta = files[file];
        meta.FirstOwn ??= time;
        if (meta.MinOwn is null || time < meta.MinOwn)
        {
            meta.MinOwn = time;
        }
    }

    /// <summary>A counted row of a message (the live reader's conditions are the caller's); the kept revision is the largest total, a tie goes to the later row.</summary>
    public void Message(ClaudeRow row, string id, string model, TokenUsage tokens, bool main, bool hasReasoning)
    {
        if (!messages.TryGetValue(id, out var message))
        {
            messages[id] = message = new MessageUnit { Tokens = tokens };
            message.Rows.Add(row);
            message.Kept = row;
            message.Model = model;
            message.Main = main;
            message.HasReasoning = hasReasoning;
            return;
        }

        message.Rows.Add(row);
        if (message.Tokens.Total <= tokens.Total)
        {
            (message.Kept, message.Model, message.Tokens, message.Main, message.HasReasoning) = (row, model, tokens, main, hasReasoning);
        }
    }

    /// <summary>
    /// Every <c>tool_use</c> block, in read order. <paramref name="model"/> is the model of the row that holds it (null when it names
    /// none). <paramref name="kind"/> and <paramref name="name"/> are set for a <c>Skill</c>, <c>Agent</c> or <c>Task</c> use.
    /// </summary>
    public void ToolUse(ClaudeRow row, string toolId, string? model, bool inReportTurn, bool main, string? kind, string? name)
    {
        if (!uses.TryAdd(toolId, model))
        {
            // A second row with the same use is a row of the invocation unit (the watermark needs its time), never a second invocation.
            if (invocations.TryGetValue(toolId, out var existing))
            {
                existing.Rows.Add(row);
            }

            return;
        }

        if (!inReportTurn && kind is not null && name is not null)
        {
            invocations[toolId] = new Invocation(row, kind, name, model, main, [row]);
        }
    }

    /// <summary>The first result of a tool call that the live reader counts (not in a report turn).</summary>
    public void ToolResult(ClaudeRow row, string toolId, bool failed, DateTimeOffset? startedAt, bool main) =>
        calls[toolId] = new Call(row, failed, startedAt, uses.GetValueOrDefault(toolId), main, [row]);

    /// <summary>A later result row for a tool use that already has one; a row of the same unit.</summary>
    public void ToolResultAgain(ClaudeRow row, string toolId)
    {
        if (calls.TryGetValue(toolId, out var call))
        {
            call.Rows.Add(row);
        }
    }

    public void Hook(ClaudeRow row, bool failed, bool main, DateTimeOffset? startedAt, string hookEvent) =>
        hooks.Add(new HookRun(row, failed, main, startedAt, hookEvent == "SessionStart"));

    public void UserTurn(ClaudeRow row, bool main) => userTurns.Add(new Turn(row, main));

    public void PermissionDenial(ClaudeRow row, bool main) => denials.Add(new Turn(row, main));

    private sealed class Slice
    {
        public TokenUsage? Tokens { get; set; }

        public bool HasReasoning { get; set; }

        private string? cliVersion;
        private bool cliMixed;

        /// <summary>
        /// The Claude Code version the counted rows of the slice record: set only when every row that records one agrees, null when none
        /// does or two differ (never one picked). A row that records none does not count against it. Not the harness version.
        /// </summary>
        public string? CliVersion => cliMixed ? null : cliVersion;

        public void SeenCli(string? version)
        {
            if (version is null)
            {
                return;
            }

            if (cliVersion is not null && !string.Equals(cliVersion, version, StringComparison.Ordinal))
            {
                cliMixed = true;
            }

            cliVersion ??= version;
        }

        public long ToolCalls { get; set; }

        public long ToolFailures { get; set; }

        public long Skills { get; set; }

        public long Subagents { get; set; }

        public long Hooks { get; set; }

        public long HookFailures { get; set; }

        public long Denials { get; set; }

        public long UserTurns { get; set; }

        public long AssistantTurns { get; set; }

        public long SubagentAssistantTurns { get; set; }

        public SliceHarness Harness { get; } = new();

        public Dictionary<(string Kind, string Name), long> Names { get; } = [];
    }

    private readonly record struct SliceKey(int File, DateOnly Day, string? Model);

    /// <param name="paddedSubagents">The subagent transcripts that no <c>Agent</c> or <c>Task</c> call matches, counted by number.</param>
    public ParseResult Build(
        Session session,
        ReadKind readKind,
        IReadOnlyList<HarnessObservation> observations,
        int paddedSubagents)
    {
        var filesRead = files.Select(f => new FileRead(f.FileKey, readKind)).ToList();
        var mainIndex = Math.Max(0, files.FindIndex(f => f.IsMain));
        var sessionFirst = files.Select(f => f.MinOwn).Where(t => t is not null).Min();
        var slices = new Dictionary<SliceKey, Slice>();
        if (sessionFirst is null)
        {
            // A session with no timestamped row has no day to put a row on: it produces no rows.
            return Result(session, [], [], filesRead);
        }

        var windows = new HarnessEvidence.Windows(observations);
        var activations = observations.Where(o => o.Kind == "activation" && o.At is not null).Select(o => o.At!.Value).ToHashSet();

        DateOnly DayOf(DateTimeOffset instant) =>
            DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, clock.LocalTimeZone).DateTime);

        // A row without a time takes the row before it, else the first timestamped row of its file, else of the main
        // transcript, else (when the main transcript records none) the earliest time of the session.
        DateTimeOffset Effective(ClaudeRow row) =>
            row.Inherited ?? files[row.File].FirstOwn ?? files[mainIndex].FirstOwn ?? sessionFirst.Value;

        DateOnly Day(ClaudeRow row) => DayOf(Effective(row));

        Slice SliceOf(int file, DateOnly day, string? model)
        {
            var key = new SliceKey(file, day, model);
            if (!slices.TryGetValue(key, out var slice))
            {
                slices[key] = slice = new Slice();
            }

            return slice;
        }

        // The version of an event is the one the harness attribution gives it (ADR-0026). Claude has one kind of harness evidence, the
        // SessionStart activation: the activation row itself, and every event whose version window it opened, carry it.
        void Event(Slice slice, DateTimeOffset? at, DateTimeOffset? startedAt, bool eligible, string? cliVersion, bool isActivationRow = false)
        {
            slice.SeenCli(cliVersion);
            var version = windows.Of(at, startedAt, eligible).Version;
            slice.Harness.Add(version, isActivationRow || version is not null ? HarnessEvidenceLevel.Activation : HarnessEvidenceLevel.None);
        }

        foreach (var message in messages.Values.Where(m => Keep(m.Rows)))
        {
            var day = DayOf(message.Rows.Min(Effective));
            var slice = SliceOf(message.Kept.File, day, message.Model);
            slice.Tokens = (slice.Tokens ?? TokenUsage.Empty).Plus(message.Tokens);
            slice.HasReasoning |= message.HasReasoning;
            if (message.Main)
            {
                slice.AssistantTurns++;
            }
            else
            {
                slice.SubagentAssistantTurns++;
            }

            Event(slice, message.Kept.Own, message.Kept.Own, message.Main, message.Kept.CliVersion);
        }

        foreach (var call in calls.Values.Where(c => Keep(c.Rows)))
        {
            var slice = SliceOf(call.Row.File, Day(call.Row), call.Model);
            slice.ToolCalls++;
            slice.ToolFailures += call.Failed ? 1 : 0;
            Event(slice, call.Row.Own, call.StartedAt, call.Main, call.Row.CliVersion);
        }

        foreach (var invocation in invocations.Values.Where(i => Keep(i.Rows)))
        {
            var slice = SliceOf(invocation.Row.File, Day(invocation.Row), invocation.Model);
            if (invocation.Kind == NameKinds.Skill)
            {
                slice.Skills++;
            }
            else
            {
                slice.Subagents++;
            }

            slice.Names[(invocation.Kind, invocation.Name)] = slice.Names.GetValueOrDefault((invocation.Kind, invocation.Name)) + 1;
            Event(slice, invocation.Row.Own, invocation.Row.Own, invocation.Main, invocation.Row.CliVersion);
        }

        foreach (var hook in hooks.Where(h => Keep([h.Row])))
        {
            var slice = SliceOf(hook.Row.File, Day(hook.Row), null);
            slice.Hooks++;
            slice.HookFailures += hook.Failed ? 1 : 0;
            var activation = hook.IsSessionStart && hook.Main && hook.Row.Own is { } time && activations.Contains(time);
            Event(slice, hook.Row.Own, hook.StartedAt, hook.Main, hook.Row.CliVersion, activation);
        }

        foreach (var turn in userTurns.Where(t => Keep([t.Row])))
        {
            var slice = SliceOf(turn.Row.File, Day(turn.Row), null);
            slice.UserTurns++;
            Event(slice, turn.Row.Own, turn.Row.Own, turn.Main, turn.Row.CliVersion);
        }

        foreach (var denial in denials.Where(t => Keep([t.Row])))
        {
            var slice = SliceOf(denial.Row.File, Day(denial.Row), null);
            slice.Denials++;
            Event(slice, denial.Row.Own, denial.Row.Own, denial.Main, denial.Row.CliVersion);
        }

        // The count of subagent transcripts that no call matches cannot be split by file: it goes on the modelless slice of the
        // main transcript, on the day of the earliest time recorded in the main transcript (else in the session). After a Clear it
        // is kept only when that time is at or after the watermark, and dropped when the main transcript records none.
        var mainFirstDay = files[mainIndex].MinOwn;
        if (paddedSubagents > 0 && (notBefore is not { } nb || (mainFirstDay is { } earliest && earliest >= nb)))
        {
            var slice = SliceOf(mainIndex, DayOf(mainFirstDay ?? sessionFirst.Value), null);
            slice.Subagents += paddedSubagents;
            slice.Names[(NameKinds.Subagent, "unknown")] = slice.Names.GetValueOrDefault((NameKinds.Subagent, "unknown")) + paddedSubagents;
            Event(slice, null, null, false, null);
        }

        var rows = new List<ContributionRecord>();
        var nameRows = new List<NameRecord>();
        foreach (var (key, slice) in slices.OrderBy(s => s.Key.File).ThenBy(s => s.Key.Day).ThenBy(s => s.Key.Model, StringComparer.Ordinal))
        {
            var id = ids.ForSlice(Source, sessionId, files[key.File].FileKey, key.Day, key.Model);
            rows.Add(SliceRow(id, key, slice, readKind));
            if (names)
            {
                nameRows.AddRange(slice.Names
                    .OrderBy(n => n.Key.Kind, StringComparer.Ordinal).ThenBy(n => n.Key.Name, StringComparer.Ordinal)
                    .Select(n => new NameRecord(id, n.Key.Kind, n.Key.Name, n.Value)));
            }
        }

        return Result(session, rows, nameRows, filesRead);
    }

    private ParseResult Result(Session session, List<ContributionRecord> rows, List<NameRecord> nameRows, List<FileRead> filesRead) =>
        new(session, contributions ? rows : null, names ? nameRows : null) { FilesRead = filesRead };

    /// <summary>The watermark test of a unit (ADR-0008, amendment of #580): every row records its own time and the earliest is at or after it.</summary>
    private bool Keep(IReadOnlyList<ClaudeRow> rows) =>
        notBefore is not { } watermark || (rows.All(r => r.Own is not null) && rows.Min(r => r.Own!.Value) >= watermark);

    private ContributionRecord SliceRow(string id, SliceKey key, Slice slice, ReadKind readKind)
    {
        var modelSlice = key.Model is not null;
        var t = slice.Tokens;
        return new ContributionRecord
        {
            ContributionId = id,
            Source = Source,
            SessionId = sessionId,
            FileKey = files[key.File].FileKey,
            Day = key.Day,
            Model = key.Model,
            InputTokens = t?.Input,
            OutputTokens = t?.Output,
            CacheReadTokens = t?.CacheRead,
            CacheWriteTokens = t?.CacheWrite,
            ReasoningTokens = slice.HasReasoning ? t?.Reasoning : null,

            // Claude Code reports no cost: the fields are null (not available), labelled as tokens only.
            CostLabel = "tokens-only",

            // Assistant turns come with a model; hooks, denials and user turns have none, so they are not available on a model slice.
            ToolCalls = slice.ToolCalls,
            ToolFailures = slice.ToolFailures,
            SkillInvocations = slice.Skills,
            SubagentInvocations = slice.Subagents,
            AssistantTurns = modelSlice ? slice.AssistantTurns : null,
            SubagentAssistantTurns = modelSlice ? slice.SubagentAssistantTurns : null,
            Hooks = modelSlice ? null : slice.Hooks,
            HookFailures = modelSlice ? null : slice.HookFailures,
            PermissionDenials = modelSlice ? null : slice.Denials,
            UserTurns = modelSlice ? null : slice.UserTurns,
            ProjectHash = StampedByWriter,
            SaltId = StampedByWriter,
            HarnessEvidence = slice.Harness.Evidence,
            HarnessVersion = slice.Harness.Version,
            CliVersion = slice.CliVersion,
            ReadKind = readKind,
            SchemaVersion = SchemaVersion,
        };
    }
}
