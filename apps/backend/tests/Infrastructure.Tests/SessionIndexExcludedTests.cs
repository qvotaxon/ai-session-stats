using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Reports;
using SessionInsights.Infrastructure.Sessions;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.TestSupport;

namespace SessionInsights.Infrastructure.Tests;

/// <summary>The index's list of excluded sessions (#552): exactly the snapshot sessions that the filtered list leaves out, never a session that is only held back or unreadable.</summary>
public sealed class SessionIndexExcludedTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    [Fact]
    public async Task SessionIndex_GetExcluded_ReturnsFilteredSnapshotSessionsOnly()
    {
        var reader = new StubReader();
        reader.Add("kept", new Session { Id = "kept", Source = SessionSource.Claude });
        reader.Add("by-list", new Session { Id = "by-list", Source = SessionSource.Claude });
        reader.Add("fork", new Session { Id = "fork", Source = SessionSource.Copilot, LooksLikeReportFork = true });
        reader.Add("skill", new Session { Id = "skill", Source = SessionSource.Copilot, Cwd = SkillAnalysisActivity.WorkingDirectory });
        reader.Add("unreadable", null);
        var excluded = Substitute.For<IExcludedSessions>();
        excluded.Contains("by-list").Returns(true);
        var runActive = false;
        var activity = Substitute.For<IReportActivity>();
        activity.HasActiveRun.Returns(_ => runActive);
        var index = new SessionIndex([reader], excluded, activity, Substitute.For<ISkillAnalysisActivity>(), Options(), TimeProvider.System, NullLogger<SessionIndex>.Instance);

        (await index.GetAllAsync(Ct)).Select(s => s.Id).ShouldBe(["kept"]);
        var result = await index.GetExcludedAsync(Ct);

        // Source in lower case, as the store keys it. The skill analysis session is never in the snapshot, and neither is the unreadable one.
        result.ShouldBe([new SessionKeyRef("claude", "by-list"), new SessionKeyRef("copilot", "fork")], ignoreOrder: true);

        // A session that appears while a report run is active is held back: it is in neither list.
        runActive = true;
        reader.Add("late", new Session { Id = "late", Source = SessionSource.Claude, LooksLikeReportFork = true });
        var held = new SessionIndex([reader], excluded, activity, Substitute.For<ISkillAnalysisActivity>(), Options(), TimeProvider.System, NullLogger<SessionIndex>.Instance);
        (await held.GetAllAsync(Ct)).ShouldBeEmpty("every session is new to a fresh index, so a run holds them all back");
        (await held.GetExcludedAsync(Ct)).ShouldBeEmpty();
    }

    private sealed class StubReader : ISessionSourceReader
    {
        private readonly Dictionary<string, Session?> sessions = [];

        public SessionSource Source => SessionSource.Claude;

        public void Add(string id, Session? session) => sessions[id] = session;

        public IReadOnlyList<SessionFileGroup> Discover() => [.. sessions.Keys.Select(id => new SessionFileGroup(id, "sig", [$"{id}.jsonl"]))];

        public Session? Parse(SessionFileGroup group, DateTimeOffset now) => sessions[group.SessionId];

        public ParseResult? ParseWithContributions(SessionFileGroup group, DateTimeOffset now, ParseOptions options) => throw new NotSupportedException();
    }
}
