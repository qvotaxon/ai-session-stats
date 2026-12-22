using System;
using System.Collections.Generic;
using System.Linq;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Application.Trends;

/// <summary>
/// Usage by name over the selected range (#640; definitions in <c>docs/metrics.md</c>). Per source, never summed, and the kinds are never
/// added up: a plugin's invocations are skill invocations too.
/// </summary>
public static class NameRules
{
    private const string Copilot = "copilot";

    private static readonly StringComparer IgnoreCase = StringComparer.OrdinalIgnoreCase;

    /// <summary>
    /// Which kinds there are and which sources record each of them. An empty result cannot tell "not recorded" from "none used", so it
    /// is not read from the rows. A name row of another kind is ignored.
    /// </summary>
    private static readonly (string Kind, Func<string, bool> RecordedBy, Func<ContributionRecord, long?>? Counter)[] Kinds =
    [
        (NameKinds.Skill, _ => true, r => r.SkillInvocations),
        (NameKinds.Subagent, _ => true, r => r.SubagentInvocations),
        (NameKinds.Plugin, source => IgnoreCase.Equals(source, Copilot), null),
    ];

    public static IReadOnlyList<NameSourceDto> Build(
        IReadOnlyList<ContributionRecord> rows, IReadOnlyList<NameRecord> names, TrendFilter filter, DateOnly today)
    {
        var to = filter.To is { } t && t < today ? t : today;
        var namesOfRow = names.ToLookup(n => n.ContributionId, StringComparer.Ordinal);
        return
        [
            .. rows
                .Where(r => (filter.Source is null || IgnoreCase.Equals(r.Source, filter.Source))
                    && TrendRules.IsOfProject(r, filter.Project)
                    && (filter.From is null || r.Day >= filter.From)
                    && r.Day <= to)
                .GroupBy(r => r.Source, IgnoreCase)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => Source(g.Key, [.. g], namesOfRow)),
        ];
    }

    private static NameSourceDto Source(
        string source, IReadOnlyList<ContributionRecord> rows, ILookup<string, NameRecord> namesOfRow)
    {
        var slices = rows.Where(r => !r.IsSessionTotal).ToList();
        var named = rows.SelectMany(r => namesOfRow[r.ContributionId], (row, name) => (row.SessionId, Name: name)).ToList();

        return new NameSourceDto(
            source,
            TrendRules.Sessions(rows),
            [
                .. Kinds.Select(k => new NameKindDto(
                    k.Kind,
                    k.Counter is null ? null : TrendRules.Sum(slices, k.Counter),
                    k.RecordedBy(source) ? Names(named.Where(n => n.Name.Kind == k.Kind)) : null)),
            ]);
    }

    private static List<NamedUsageDto> Names(IEnumerable<(string SessionId, NameRecord Name)> rows) =>
        [
            .. rows
                .GroupBy(r => r.Name.Name is "" or "unknown" ? null : r.Name.Name, StringComparer.Ordinal)
                .Select(g => new NamedUsageDto(g.Key, g.Sum(r => r.Name.Count), g.Select(r => r.SessionId).Distinct(IgnoreCase).Count()))
                .OrderByDescending(n => n.Invocations)
                .ThenBy(n => n.Name is null)
                .ThenBy(n => n.Name, IgnoreCase)
                .ThenBy(n => n.Name, StringComparer.Ordinal),
        ];
}
