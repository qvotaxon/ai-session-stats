using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using SessionInsights.Domain.Sessions;

namespace SessionInsights.Infrastructure.Sessions;

internal static class HarnessEvidence
{
    private static readonly Regex VersionPattern = new(
        @"^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly ConcurrentDictionary<string, Regex> ClaudePaths = new();

    public static string? Version(string? value) =>
        value is { Length: > 0 and <= 120 } && VersionPattern.IsMatch(value) ? value : null;

    public static bool IsPlugin(string? name, string pluginName, string marketplace) =>
        name == pluginName || name == $"{pluginName}@{marketplace}";

    private static Regex ClaudePath(string pluginName) => ClaudePaths.GetOrAdd(pluginName, name => new Regex(
        $@"(?:^|[\\/]){Regex.Escape(name)}[\\/]+(?<version>\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?)[\\/]+",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking));

    private static readonly Regex ContractLine = new(
        @"msdc-harness-version:[ \t]*(?<name>[A-Za-z0-9._-]+)@(?<version>\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?)",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    // ADR-0006 (kept by ADR-0026): the first line whose name is the configured plugin wins; lines for other names and unknown keys are ignored.
    private static string? Contract(string? text, string pluginName) =>
        text is null ? null : ContractLine.Matches(text)
            .Where(m => m.Groups["name"].Value == pluginName)
            .Select(m => Version(m.Groups["version"].Value)).FirstOrDefault();

    private static string? AdditionalContextText(JsonElement? attachment) =>
        attachment.Get("content") is { } content
            ? content.ValueKind switch
            {
                JsonValueKind.String => content.GetString(),
                JsonValueKind.Array => string.Join('\n', content.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString())),
                _ => null,
            }
            : null;

    // ADR-0026: the SessionStart attachment rows of one session start are one run; the run is one activation, and only
    // rows that carry harness evidence (a contract line for the plugin, or a plugin path in stdout) take part in it.
    public sealed class SessionStartRun(string pluginName)
    {
        private bool hasRows;
        private bool lastWasAdditionalContext;
        private string? lastToolUseId;
        private string? contract;
        private readonly List<string> pathVersions = [];
        private (DateTimeOffset? At, string? CliVersion)? evidence;

        // Adds a SessionStart attachment row. Returns the observation of the previous run when this row begins a new one.
        public HarnessObservation? Add(JsonElement? attachment, DateTimeOffset? at, string? cliVersion)
        {
            var type = attachment.Str("type");
            var toolUseId = type == "hook_success" ? attachment.Str("toolUseID") : null;
            var completed = hasRows && (lastWasAdditionalContext || (toolUseId is not null && lastToolUseId is not null && toolUseId != lastToolUseId))
                ? End()
                : null;

            var stdout = attachment.Str("stdout");
            var rowContract = type switch
            {
                "hook_success" => Contract(stdout, pluginName),
                "hook_additional_context" => Contract(AdditionalContextText(attachment), pluginName),
                _ => null,
            };
            var rowPaths = stdout is null
                ? []
                : ClaudePath(pluginName).Matches(stdout).Select(m => Version(m.Groups["version"].Value)).OfType<string>().Distinct().ToArray();
            if (rowContract is not null || rowPaths.Length > 0)
            {
                contract ??= rowContract;
                pathVersions.AddRange(rowPaths.Except(pathVersions));
                if (evidence is null || (at is not null && (evidence.Value.At is null || at < evidence.Value.At)))
                {
                    evidence = (at, Version(cliVersion));
                }
            }

            hasRows = true;
            lastWasAdditionalContext = type == "hook_additional_context";
            lastToolUseId = toolUseId ?? lastToolUseId;
            return completed;
        }

        // Ends the current run (any other row, or the end of the file) and returns its activation, if it had evidence.
        public HarnessObservation? End()
        {
            var observation = evidence is { } found
                ? Observe(found.At, found.CliVersion)
                : null;
            hasRows = false;
            lastWasAdditionalContext = false;
            lastToolUseId = null;
            contract = null;
            pathVersions.Clear();
            evidence = null;
            return observation;
        }

        private HarnessObservation Observe(DateTimeOffset? at, string? cliVersion)
        {
            var (version, kind) = contract switch
            {
                null => (pathVersions.Count == 1 ? pathVersions[0] : null, pathVersions.Count == 1 ? "hookPath" : "conflicting"),
                _ when pathVersions.Count == 0 || (pathVersions.Count == 1 && pathVersions[0] == contract) => (contract, "contract"),
                _ => ((string?)null, "conflicting"),
            };
            return new HarnessObservation(at, "activation", version, kind, cliVersion);
        }
    }

    public static HarnessObservation? CopilotSessionStart(
        JsonElement? data, DateTimeOffset? at, string? cliVersion, string pluginName) =>
        data.Str("hookType") == "sessionStart" && Contract(data.Get("output").Str("additionalContext"), pluginName) is { } version
            ? new HarnessObservation(at, "activation", version, "contract", Version(cliVersion))
            : null;

    public static HarnessObservation? Copilot(
        JsonElement? data, DateTimeOffset? at, string? cliVersion, string pluginName, string marketplace) =>
        IsPlugin(data.Str("pluginName"), pluginName, marketplace)
            ? new HarnessObservation(at, "invocation", Version(data.Str("pluginVersion")),
                Version(data.Str("pluginVersion")) is null ? "unknown" : "invocation", Version(cliVersion))
            : null;

    /// <summary>
    /// The version windows of ADR-0026: an activation opens a window that runs to the next one. One rule for every counted
    /// event, so the activity groups and the harness fields of a slice (ADR-0008) cannot disagree.
    /// </summary>
    public sealed class Windows
    {
        private readonly (DateTimeOffset At, string? Version, string? CliVersion)[] boundaries;
        private readonly HashSet<DateTimeOffset> boundaryTimes;
        private readonly bool hasUntimedActivation;

        public Windows(IReadOnlyList<HarnessObservation> observations)
        {
            var activations = observations.Where(o => o.Kind == "activation").ToArray();
            boundaries = [.. activations.Where(o => o.At is not null).GroupBy(o => o.At!.Value).OrderBy(g => g.Key)
                .Select(g =>
                {
                    var candidates = g.Select(o => (o.Version, o.CliVersion)).Distinct().ToArray();
                    return (At: g.Key, Version: candidates.Length == 1 ? candidates[0].Version : null,
                        CliVersion: candidates.Length == 1 ? candidates[0].CliVersion : null);
                })];
            hasUntimedActivation = activations.Any(o => o.At is null);
            boundaryTimes = [.. boundaries.Select(b => b.At)];
        }

        /// <summary>The version window that holds an event, or null values when the event is outside every window.</summary>
        public (string? Version, string? CliVersion) Of(DateTimeOffset? at, DateTimeOffset? startedAt, bool eligible)
        {
            if (at is not { } time)
            {
                return (null, null);
            }

            var index = -1;
            while (index + 1 < boundaries.Length && boundaries[index + 1].At < time)
            {
                index++;
            }

            // Same-timestamp events and subagents cannot reliably be assigned to a main-session activation.
            var known = eligible && index >= 0
                && !hasUntimedActivation && startedAt > boundaries[index].At
                && startedAt <= at && !boundaryTimes.Contains(time);
            return known && boundaries[index].Version is { } version ? (version, boundaries[index].CliVersion) : (null, null);
        }
    }

    public static IReadOnlyList<HarnessActivity> Attribute(
        IReadOnlyList<HarnessObservation> observations,
        IReadOnlyList<(DateTimeOffset? At, DateTimeOffset? StartedAt, bool Tool, bool Failed, bool Eligible)> events)
    {
        var windows = new Windows(observations);
        var groups = new Dictionary<(string? Version, string? CliVersion), (int Tools, int FailedTools, int Hooks, int FailedHooks)>();
        foreach (var e in events.OrderBy(e => e.At))
        {
            var key = windows.Of(e.At, e.StartedAt, e.Eligible);
            var current = groups.GetValueOrDefault(key);
            groups[key] = (current.Tools + (e.Tool ? 1 : 0), current.FailedTools + (e.Tool && e.Failed ? 1 : 0),
                current.Hooks + (e.Tool ? 0 : 1), current.FailedHooks + (!e.Tool && e.Failed ? 1 : 0));
        }

        return [.. groups.Select(g => new HarnessActivity(g.Key.Version, g.Key.CliVersion,
            g.Value.Tools, g.Value.FailedTools, g.Value.Hooks, g.Value.FailedHooks))];
    }
}
