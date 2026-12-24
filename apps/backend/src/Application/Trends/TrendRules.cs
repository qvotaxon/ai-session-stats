using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SessionInsights.Application.Snapshots;
using SessionInsights.Domain.Sessions;

namespace SessionInsights.Application.Trends;

/// <summary>The filters of a trends request, already parsed. The days are local and inclusive.</summary>
public sealed record TrendFilter(DateOnly? From = null, DateOnly? To = null, string? Source = null, string? Project = null);

public sealed record TrendFigures(
    IReadOnlyList<TrendProjectDto> Projects,
    IReadOnlyList<SourceSessionsDto> SessionsWithoutProjectName,
    IReadOnlyList<TrendSourceDto> Sources)
{
    public static TrendFigures Empty { get; } = new([], [], []);
}

/// <summary>
/// The weekly figures of the stored rows (#550; definitions in <c>docs/metrics.md</c>). Every figure is per source and Claude and Copilot
/// are never added up. Sums use slices only, so a session total is never added to the slices of its session; session counts use every row.
/// </summary>
public static class TrendRules
{
    private static readonly StringComparer IgnoreCase = StringComparer.OrdinalIgnoreCase;

    public static TrendFigures Build(
        IReadOnlyList<ContributionRecord> rows, TrendFilter filter, IReadOnlyList<Session> sessions, DateOnly today)
    {
        var ofSources = rows.Where(r => filter.Source is null || IgnoreCase.Equals(r.Source, filter.Source)).ToList();
        var names = ProjectNames(ofSources, sessions);
        var sources = ofSources
            .GroupBy(r => r.Source, IgnoreCase)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Where(g => g.Any(r => IsOfProject(r, filter.Project)))
            .Select(g => Source(g.Key, [.. g], filter, today))
            .ToList();

        return new TrendFigures(Projects(ofSources, names), SessionsWithoutName(ofSources, names), sources);
    }

    internal static bool IsOfProject(ContributionRecord row, string? project) => project is null || IgnoreCase.Equals(row.ProjectHash, project);

    private static string SessionKey(string source, string sessionId) => source + "\n" + sessionId;

    internal static int Sessions(IEnumerable<ContributionRecord> rows) => rows.Select(r => r.SessionId).Distinct(IgnoreCase).Count();

    /// <summary>The folder name per stored project hash, from the sessions still on disk; the newest session wins.</summary>
    private static Dictionary<string, string> ProjectNames(IReadOnlyList<ContributionRecord> rows, IReadOnlyList<Session> sessions)
    {
        var onDisk = new Dictionary<string, Session>(IgnoreCase);
        foreach (var session in sessions.Where(s => !string.IsNullOrEmpty(s.Project)))
        {
            onDisk[SessionKey(session.Source.ToString(), session.Id)] = session;
        }

        var newest = new Dictionary<string, Session>(IgnoreCase);
        foreach (var row in rows)
        {
            if (onDisk.TryGetValue(SessionKey(row.Source, row.SessionId), out var session)
                && (!newest.TryGetValue(row.ProjectHash, out var named) || session.LastActivityAt > named.LastActivityAt))
            {
                newest[row.ProjectHash] = session;
            }
        }

        return newest.ToDictionary(n => n.Key, n => n.Value.Project!, IgnoreCase);
    }

    private static List<TrendProjectDto> Projects(IReadOnlyList<ContributionRecord> rows, IReadOnlyDictionary<string, string> names) =>
        [
            .. rows
                .Where(r => names.ContainsKey(r.ProjectHash))
                .GroupBy(r => r.ProjectHash, IgnoreCase)
                .Select(g => new TrendProjectDto(g.Key, names[g.Key], g.Min(r => r.Day), SessionsPerSource(g)))
                .OrderBy(p => p.Name, IgnoreCase)
                .ThenBy(p => p.From)
                .ThenBy(p => p.Id, StringComparer.Ordinal),
        ];

    private static List<SourceSessionsDto> SessionsWithoutName(
        IReadOnlyList<ContributionRecord> rows, IReadOnlyDictionary<string, string> names) =>
        SessionsPerSource(rows
            .GroupBy(r => SessionKey(r.Source, r.SessionId), IgnoreCase)
            .Where(g => !g.Any(r => names.ContainsKey(r.ProjectHash)))
            .SelectMany(g => g));

    /// <summary>Only sources with a session are listed.</summary>
    private static List<SourceSessionsDto> SessionsPerSource(IEnumerable<ContributionRecord> rows) =>
        [
            .. rows
                .GroupBy(r => r.Source, IgnoreCase)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new SourceSessionsDto(g.Key, Sessions(g))),
        ];

    /// <param name="rows">All rows of one source, of every project: the history of the source starts at its first row.</param>
    private static TrendSourceDto Source(string source, IReadOnlyList<ContributionRecord> rows, TrendFilter filter, DateOnly today)
    {
        var historyFrom = rows.Min(r => r.Day);
        var from = filter.From is { } f && f > historyFrom ? f : historyFrom;
        var to = filter.To is { } t && t < today ? t : today;

        var weeks = new List<TrendWeekDto>();
        if (from <= to)
        {
            var inRange = rows
                .Where(r => IsOfProject(r, filter.Project) && r.Day >= from && r.Day <= to)
                .ToLookup(r => Monday(r.Day));
            for (var monday = Monday(from); monday <= to; monday = monday.AddDays(7))
            {
                weeks.Add(Week(monday, [.. inRange[monday]], filter, today));
            }
        }

        return new TrendSourceDto(source, historyFrom, OtherProjectKeys(rows, filter.Project), weeks);
    }

    private static List<DayRangeDto> OtherProjectKeys(IReadOnlyList<ContributionRecord> rows, string? project)
    {
        if (project is null)
        {
            return [];
        }

        var own = rows.Where(r => IsOfProject(r, project)).Select(r => r.SaltId).ToHashSet(StringComparer.Ordinal);
        return
        [
            .. rows
                .Where(r => !own.Contains(r.SaltId))
                .GroupBy(r => r.SaltId, StringComparer.Ordinal)
                .Select(g => new DayRangeDto(g.Min(r => r.Day), g.Max(r => r.Day)))
                .OrderBy(range => range.From)
                .ThenBy(range => range.To),
        ];
    }

    private static DateOnly Monday(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    private static TrendWeekDto Week(DateOnly monday, IReadOnlyList<ContributionRecord> rows, TrendFilter filter, DateOnly today)
    {
        var date = monday.ToDateTime(TimeOnly.MinValue);
        var week = string.Create(CultureInfo.InvariantCulture, $"{ISOWeek.GetYear(date):D4}-W{ISOWeek.GetWeekOfYear(date):D2}");

        // Today is never before the Monday of a listed week, so adding six days cannot pass the last date a DateOnly holds.
        var complete = (filter.From is null || monday >= filter.From)
            && monday.AddDays(6) < today
            && (filter.To is null || monday.AddDays(6) <= filter.To);

        if (rows.Count == 0)
        {
            return new TrendWeekDto(week, complete, null, null, null, null, null, null, [], null, null, null, null, null, null, null, null, null);
        }

        var slices = rows.Where(r => !r.IsSessionTotal).ToList();
        var skills = Sum(slices, r => r.SkillInvocations);
        var subagents = Sum(slices, r => r.SubagentInvocations);
        return new TrendWeekDto(
            week,
            complete,
            Sessions(rows),
            Sum(slices, r => r.InputTokens),
            Sum(slices, r => r.OutputTokens),
            Sum(slices, r => r.CacheReadTokens),
            Sum(slices, r => r.CacheWriteTokens),
            Sum(slices, r => r.ReasoningTokens),
            Models(rows),
            Sum(slices, r => r.ToolCalls),
            Sum(slices, r => r.ToolFailures),
            Sum(slices, r => r.Hooks),
            Sum(slices, r => r.HookFailures),
            skills,
            skills is null ? null : Sessions(slices.Where(r => r.SkillInvocations > 0)),
            subagents,
            subagents is null ? null : Sessions(slices.Where(r => r.SubagentInvocations > 0)),
            Sessions(rows.Where(r => r.HarnessUsed)));
    }

    /// <summary>The sum of the values that are there; null when there is none.</summary>
    internal static long? Sum(IEnumerable<ContributionRecord> rows, Func<ContributionRecord, long?> measure) =>
        rows.Select(measure).Aggregate((long?)null, (sum, value) => value is null ? sum : (sum ?? 0) + value);

    /// <summary>Reasoning is part of the output tokens and is not added again.</summary>
    private static long? ModelTokens(ContributionRecord row) =>
        row is { InputTokens: null, OutputTokens: null, CacheReadTokens: null, CacheWriteTokens: null }
            ? null
            : (row.InputTokens ?? 0) + (row.OutputTokens ?? 0) + (row.CacheReadTokens ?? 0) + (row.CacheWriteTokens ?? 0);

    /// <summary>
    /// A named model counts the sessions of every row for it, a session total included: a session can have only a per-model total.
    /// Tokens come from slices only.
    /// </summary>
    private static List<TrendModelDto> Models(IReadOnlyList<ContributionRecord> rows) =>
        [
            .. rows
                // Without a model name only the tokens of slices count: the Copilot slice without a model also holds the counters of every session.
                .Where(r => !string.IsNullOrEmpty(r.Model) || (!r.IsSessionTotal && ModelTokens(r) is not null))
                .GroupBy(r => string.IsNullOrEmpty(r.Model) ? null : r.Model, StringComparer.Ordinal)
                .Select(g => new TrendModelDto(g.Key, Sum(g.Where(r => !r.IsSessionTotal), ModelTokens), Sessions(g)))
                .OrderByDescending(m => m.Tokens)
                .ThenBy(m => m.Model is null)
                .ThenBy(m => m.Model, StringComparer.Ordinal),
        ];
}
