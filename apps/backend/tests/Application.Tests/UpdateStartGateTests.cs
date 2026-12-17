using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Application.Reports;
using SessionInsights.Application.Sessions;
using SessionInsights.Domain.Reports;
using SessionInsights.Domain.Sessions;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests;

/// <summary>From the moment an update start is accepted, new report and Evolve runs are refused with 409 (ADR-0024).</summary>
public sealed class UpdateStartGateTests
{
    private const string Refusal = "An update is starting. Try again in a few minutes.";
    private const string SessionId = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";

    private readonly IUpdateStartGate gate = Substitute.For<IUpdateStartGate>();
    private readonly IReportCoordinator coordinator = Substitute.For<IReportCoordinator>();
    private readonly ISessionIndex index = Substitute.For<ISessionIndex>();
    private readonly ISkillAnalyzer analyzer = Substitute.For<ISkillAnalyzer>();

    [Fact]
    public async Task A_report_start_is_refused_while_an_update_is_starting()
    {
        gate.EnterStart().Returns(_ => throw new ConflictException(Refusal));
        var handler = new StartReportCommandHandler(coordinator, gate);

        var thrown = await Should.ThrowAsync<ConflictException>(async () =>
            await handler.Handle(new StartReportCommand(SessionId), TestContext.Current.CancellationToken));

        thrown.Message.ShouldBe(Refusal);
        await coordinator.DidNotReceive().StartAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_report_start_goes_through_when_no_update_is_starting()
    {
        var registration = Substitute.For<IDisposable>();
        gate.EnterStart().Returns(registration);
        coordinator.StartAsync(SessionId, Arg.Any<CancellationToken>()).Returns(new ReportRun
        {
            Id = "r1",
            SessionId = SessionId,
            Version = 1,
            Status = ReportStatus.Queued,
            Cli = SessionSource.Claude,
            StartedAt = DateTimeOffset.UnixEpoch,
        });
        var handler = new StartReportCommandHandler(coordinator, gate);

        var run = await handler.Handle(new StartReportCommand(SessionId), TestContext.Current.CancellationToken);

        run.SessionId.ShouldBe(SessionId);
        await coordinator.Received(1).StartAsync(SessionId, Arg.Any<CancellationToken>());
        registration.Received(1).Dispose();
    }

    [Fact]
    public async Task A_report_start_stays_registered_until_the_run_is_counted_and_is_released_when_it_fails()
    {
        var registration = Substitute.For<IDisposable>();
        gate.EnterStart().Returns(registration);
        coordinator.StartAsync(SessionId, Arg.Any<CancellationToken>()).Returns<Task<ReportRun>>(_ =>
        {
            registration.DidNotReceive().Dispose();
            throw new NotFoundException("Session was not found.");
        });
        var handler = new StartReportCommandHandler(coordinator, gate);

        await Should.ThrowAsync<NotFoundException>(async () =>
            await handler.Handle(new StartReportCommand(SessionId), TestContext.Current.CancellationToken));

        registration.Received(1).Dispose();
    }

    [Fact]
    public async Task An_evolve_analysis_is_refused_while_an_update_is_starting_before_anything_is_looked_up()
    {
        gate.EnterStart().Returns(_ => throw new ConflictException(Refusal));
        var handler = new EvolveQueryHandler(index, analyzer, gate);
        var query = new AnalyzeSkillsQuery(SessionId, null, null, null, "claude", Consent: true);

        var thrown = await Should.ThrowAsync<ConflictException>(async () => await handler.Handle(query, TestContext.Current.CancellationToken));

        thrown.Message.ShouldBe(Refusal);
        await index.DidNotReceive().FindAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await analyzer.DidNotReceive().AnalyzeAsync(Arg.Any<IReadOnlyList<Session>>(), Arg.Any<DateTimeOffset?>(), Arg.Any<DateTimeOffset?>(),
            Arg.Any<SessionSource>(), Arg.Any<SkillAnalysisScope>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Listing_the_evolve_projects_is_not_refused_while_an_update_is_starting()
    {
        gate.EnterStart().Returns(_ => throw new ConflictException(Refusal));
        index.GetAllAsync(Arg.Any<CancellationToken>()).Returns(new ValueTask<IReadOnlyList<Session>>([]));
        var handler = new EvolveQueryHandler(index, analyzer, gate);

        (await handler.Handle(new ListEvolveProjectsQuery(), TestContext.Current.CancellationToken)).ShouldBeEmpty();
    }
}
