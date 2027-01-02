using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace SessionInsights.Application.Trends;

/// <summary>The answer of <c>GET /api/v1/trends</c> (#550). It holds no name of an agent, skill or plugin, no session id and no salt id.</summary>
public sealed record TrendsDto(
    string UsageHistory,
    bool ClearPending,
    bool StoreUnreadable,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? HeldSessions,
    IReadOnlyList<TrendProjectDto> Projects,
    IReadOnlyList<SourceSessionsDto> SessionsWithoutProjectName,
    IReadOnlyList<TrendSourceDto> Sources,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Stopped = false);

/// <summary>A project the filter can offer: its stored hash, the folder name of a session still on disk and its first stored day.</summary>
public sealed record TrendProjectDto(string Id, string Name, DateOnly From, IReadOnlyList<SourceSessionsDto> Sessions);

/// <summary>A session count of one source. Claude and Copilot are never added up, so a count over both is a list of these.</summary>
public sealed record SourceSessionsDto(string Source, int Sessions);

public sealed record TrendSourceDto(
    string Source,
    DateOnly HistoryFrom,
    IReadOnlyList<DayRangeDto> OtherProjectKeys,
    IReadOnlyList<TrendWeekDto> Weeks);

public sealed record DayRangeDto(DateOnly From, DateOnly To);

/// <summary>
/// One ISO week of one source. Null means "not known or not available", never 0: in a week without stored rows every figure is null and
/// <see cref="Models"/> is empty.
/// </summary>
public sealed record TrendWeekDto(
    string Week,
    bool Complete,
    int? Sessions,
    long? InputTokens,
    long? OutputTokens,
    long? CacheReadTokens,
    long? CacheWriteTokens,
    long? ReasoningTokens,
    IReadOnlyList<TrendModelDto> Models,
    long? ToolCalls,
    long? ToolFailures,
    long? Hooks,
    long? HookFailures,
    long? SkillInvocations,
    int? SessionsWithSkills,
    long? SubagentInvocations,
    int? SessionsWithSubagents,
    int? HarnessSessions);

/// <summary>Tokens and sessions of one model; <see cref="Model"/> is null for tokens stored without a model name.</summary>
public sealed record TrendModelDto(string? Model, long? Tokens, int Sessions);
