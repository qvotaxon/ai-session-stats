using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Shouldly;
using SessionInsights.Application.Common;
using SessionInsights.Application.Sessions;
using SessionInsights.Domain.Sessions;
using Xunit;

namespace SessionInsights.Application.Tests;

public sealed class OverviewTests
{
    [Fact]
    public void Session_discovery_uses_configured_cli_homes_unless_transcript_roots_are_explicit()
    {
        var options = new SessionInsightsOptions
        {
            ClaudeConfigDir = Path.Combine(Path.GetTempPath(), "custom-claude"),
            CopilotHome = Path.Combine(Path.GetTempPath(), "custom-copilot"),
        };
        options.ResolveClaudeRoot().ShouldBe(Path.Combine(options.ClaudeConfigDir, "projects"));
        options.ResolveCopilotRoot().ShouldBe(Path.Combine(options.CopilotHome, "session-state"));
        options.ClaudeRoot = Path.Combine(Path.GetTempPath(), "explicit-claude");
        options.CopilotRoot = Path.Combine(Path.GetTempPath(), "explicit-copilot");
        options.ResolveClaudeRoot().ShouldBe(options.ClaudeRoot);
        options.ResolveCopilotRoot().ShouldBe(options.CopilotRoot);
    }

    [Fact]
    public void Copilot_home_is_the_configured_home()
    {
        var options = new SessionInsightsOptions { CopilotHome = Path.Combine(Path.GetTempPath(), "custom-copilot") };

        options.ResolveCopilotHome().ShouldBe(options.CopilotHome);
    }

    [Fact]
    public void Copilot_home_ignores_an_explicit_transcript_root()
    {
        var options = new SessionInsightsOptions
        {
            CopilotHome = Path.Combine(Path.GetTempPath(), "custom-copilot"),
            CopilotRoot = Path.Combine(Path.GetTempPath(), "explicit-copilot"),
        };

        options.ResolveCopilotHome().ShouldBe(options.CopilotHome);
    }

    [Fact]
    public async Task Overview_aggregates_all_sessions_keeps_versions_and_providers_separate_and_counts_unknowns()
    {
        var index = Substitute.For<ISessionIndex>();
        var reports = Substitute.For<IReportCoordinator>();
        var now = DateTimeOffset.UtcNow;
        var sessions = Enumerable.Range(0, 110).Select(i => new Session
        {
            Id = i.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Source = i == 0 ? SessionSource.Claude : SessionSource.Copilot,
            LastActivityAt = now.AddDays(-i),
            Tokens = new TokenUsage(10, 0, 0, 0, 0),
            ToolCallsSucceeded = 1,
            Harness = i > 1 ? HarnessInfo.Empty : new HarnessInfo(
            [
                new HarnessObservation(now, i == 0 ? "activation" : "invocation", "0.26.1", i == 0 ? "hookPath" : "invocation", "1.0.0"),
                new HarnessObservation(now, "invocation", null, "unknown", "1.0.0"),
            ], i == 0 ? [new HarnessActivity("0.26.1", "1.0.0", 1, 0, 0, 0)] : []),
        }).ToArray();
        index.GetAllAsync(Arg.Any<CancellationToken>()).Returns(new ValueTask<IReadOnlyList<Session>>(sessions));

        var result = await new GetOverviewQueryHandler(index, reports, TimeProvider.System)
            .Handle(new GetOverviewQuery(), TestContext.Current.CancellationToken);

        result.TotalSessions.ShouldBe(110);
        result.TotalTokens.ShouldBe(1100);
        result.RecentSessions.Select(s => s.Id).ShouldBe(["0", "1", "2"]);
        result.SessionsWithVersionEvidence.ShouldBe(2);
        result.AttributedHealthEvents.ShouldBe(1);
        result.TotalHealthEvents.ShouldBe(110);
        result.HarnessVersions.Count.ShouldBe(2);
        result.HarnessVersions.Single(v => v.Source == "copilot").ToolCalls.ShouldBe(0);
        result.HarnessVersions.Single(v => v.Source == "claude").ToolCalls.ShouldBe(1);
        result.HarnessVersions.Single(v => v.Source == "claude").SessionIds.ShouldBe(["0"]);
    }

    [Fact]
    public async Task Overview_orders_harness_versions_per_source_newest_semantic_version_first()
    {
        var index = Substitute.For<ISessionIndex>();
        var reports = Substitute.For<IReportCoordinator>();
        var now = DateTimeOffset.UtcNow;
        (SessionSource Source, string Version, string? Cli)[] input =
        [
            (SessionSource.Copilot, "0.9.0", "1.0.0"),
            (SessionSource.Copilot, "0.37.0", null),
            (SessionSource.Copilot, "0.36.0", "1.0.8"),
            (SessionSource.Claude, "0.9.0", null),
            (SessionSource.Copilot, "0.36.0", null),
            (SessionSource.Copilot, "0.36.0-rc.1", "1.0.0"),
            (SessionSource.Copilot, "0.36.0", "1.0.9"),
            (SessionSource.Claude, "0.10.0", null),
            (SessionSource.Copilot, "0.36.0", "1.0.10"),
            (SessionSource.Copilot, "0.36.0", "1.0.9"),
        ];
        var sessions = input.Select((x, i) => new Session
        {
            Id = i.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Source = x.Source,
            LastActivityAt = now,
            Harness = new HarnessInfo([new HarnessObservation(now, "invocation", x.Version, "invocation", x.Cli)], []),
        }).ToArray();
        index.GetAllAsync(Arg.Any<CancellationToken>()).Returns(new ValueTask<IReadOnlyList<Session>>(sessions));

        var result = await new GetOverviewQueryHandler(index, reports, TimeProvider.System)
            .Handle(new GetOverviewQuery(), TestContext.Current.CancellationToken);

        result.HarnessVersions.Select(v => (v.Source, v.Version, v.CliVersion)).ToArray().ShouldBe(
        [
            ("claude", "0.10.0", null),
            ("claude", "0.9.0", null),
            ("copilot", "0.37.0", null),
            ("copilot", "0.36.0", "1.0.10"),
            ("copilot", "0.36.0", "1.0.9"),
            ("copilot", "0.36.0", "1.0.8"),
            ("copilot", "0.36.0", null),
            ("copilot", "0.36.0-rc.1", "1.0.0"),
            ("copilot", "0.9.0", "1.0.0"),
        ]);
    }

    [Fact]
    public async Task Overview_splits_a_versions_activations_by_evidence_and_leaves_activations_the_total()
    {
        var index = Substitute.For<ISessionIndex>();
        var reports = Substitute.For<IReportCoordinator>();
        var now = DateTimeOffset.UtcNow;
        var session = new Session
        {
            Id = "s",
            Source = SessionSource.Claude,
            LastActivityAt = now,
            Harness = new HarnessInfo(
            [
                new HarnessObservation(now, "activation", "0.26.1", "contract", "1.0.0"),
                new HarnessObservation(now.AddMinutes(1), "activation", "0.26.1", "contract", "1.0.0"),
                new HarnessObservation(now.AddMinutes(2), "activation", "0.26.1", "hookPath", "1.0.0"),
                new HarnessObservation(now.AddMinutes(3), "activation", null, "conflicting", "1.0.0"),
                new HarnessObservation(now.AddMinutes(4), "invocation", "0.26.1", "invocation", "1.0.0"),
            ], []),
        };
        index.GetAllAsync(Arg.Any<CancellationToken>()).Returns(new ValueTask<IReadOnlyList<Session>>([session]));

        var result = await new GetOverviewQueryHandler(index, reports, TimeProvider.System)
            .Handle(new GetOverviewQuery(), TestContext.Current.CancellationToken);

        var version = result.HarnessVersions.Single();
        version.Activations.ShouldBe(3);
        version.ContractActivations.ShouldBe(2);
        version.HookPathActivations.ShouldBe(1);
        version.DirectInvocations.ShouldBe(1);
    }

    [Fact]
    public async Task Overview_counts_sessions_whose_last_activity_fell_in_each_seven_day_window()
    {
        var index = Substitute.For<ISessionIndex>();
        var reports = Substitute.For<IReportCoordinator>();
        var now = new DateTimeOffset(2026, 11, 12, 10, 0, 0, TimeSpan.Zero);
        var lastActivity = new Dictionary<string, DateTimeOffset>
        {
            ["future"] = now.AddMinutes(1),
            ["now"] = now,
            ["recent-edge"] = now.AddDays(-7),
            ["recent-inside"] = now.AddDays(-3),
            ["previous-just-before-edge"] = now.AddDays(-7).AddTicks(-1),
            ["previous-inside"] = now.AddDays(-10),
            ["previous-edge"] = now.AddDays(-14),
            ["older-just-before-edge"] = now.AddDays(-14).AddTicks(-1),
            ["old"] = now.AddDays(-30),
        };
        var sessions = lastActivity.Select(x => new Session
        {
            Id = x.Key,
            Source = SessionSource.Claude,
            LastActivityAt = x.Value,
            Harness = HarnessInfo.Empty,
        }).ToArray();
        index.GetAllAsync(Arg.Any<CancellationToken>()).Returns(new ValueTask<IReadOnlyList<Session>>(sessions));

        var result = await new GetOverviewQueryHandler(index, reports, new FixedTime(now))
            .Handle(new GetOverviewQuery(), TestContext.Current.CancellationToken);

        // The recent window keeps its existing bounds: 7 days back up to now, both ends included.
        result.RecentlyActiveSessions.ShouldBe(3);
        // The previous window is 14 days back up to, but not including, 7 days back: the two windows never overlap.
        result.PreviousWeekActiveSessions.ShouldBe(3);
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
