using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.Trends;
using SessionInsights.Domain.Sessions;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.Trends;

public sealed class GetTrendsTests
{
    private static readonly ClearMarkerRead NoMarker = new(ClearMarkerState.Missing, null);
    private static readonly ClearMarkerRead Marker = new(ClearMarkerState.Ok, DateTimeOffset.UnixEpoch);

    private readonly ISnapshotStore _store = Substitute.For<ISnapshotStore>();
    private readonly IConsentService _consent = Substitute.For<IConsentService>();
    private readonly IHeldSessionCount _held = Substitute.For<IHeldSessionCount>();
    private readonly ISessionIndex _index = Substitute.For<ISessionIndex>();

    public GetTrendsTests()
    {
        _store.ReadClearMarkerAsync(Arg.Any<CancellationToken>()).Returns(NoMarker);
        _store.ReadAsync(Arg.Any<CancellationToken>()).Returns(Read(SnapshotHealth.Ok));
        _consent.StateOf(ConsentKinds.UsageHistory).Returns(ConsentState.Given);
        _held.Count.Returns((int?)null);
        _index.GetAllAsync(Arg.Any<CancellationToken>())
            .Returns(new ValueTask<IReadOnlyList<Session>>([new Session { Id = "s1", Source = SessionSource.Claude, Project = "app" }]));
    }

    [Fact]
    public async Task Handle_Given_ReturnsTheSeriesAndTheProjects()
    {
        var trends = await HandleAsync();

        trends.UsageHistory.ShouldBe("given");
        trends.ClearPending.ShouldBeFalse();
        trends.StoreUnreadable.ShouldBeFalse();
        trends.Sources.Single().Source.ShouldBe("claude");
        trends.Projects.Single().Name.ShouldBe("app");
    }

    [Theory]
    [InlineData(SnapshotHealth.IndexUnreadable)]
    [InlineData(SnapshotHealth.JournalUnreadable)]
    public async Task Trends_StoreUnreadable_NoSeries(SnapshotHealth health)
    {
        _store.ReadAsync(Arg.Any<CancellationToken>()).Returns(Read(health));

        var trends = await HandleAsync();

        trends.StoreUnreadable.ShouldBeTrue();
        ShouldHaveNoSeries(trends);
    }

    [Fact]
    public async Task Trends_HeldSessions_AbsentBeforeFirstPass()
    {
        var trends = await HandleAsync();

        trends.HeldSessions.ShouldBeNull();
        JsonSerializer.Serialize(trends, JsonSerializerOptions.Web).ShouldNotContain("heldSessions");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task Trends_HeldSessions_CountAfterPass(int count)
    {
        _held.Count.Returns(count);

        (await HandleAsync()).HeldSessions.ShouldBe(count);
    }

    [Fact]
    public async Task Handle_MarkerPresent_NeverReadsTheRows()
    {
        _store.ReadClearMarkerAsync(Arg.Any<CancellationToken>()).Returns(Marker);
        _store.ReadAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new IOException("held by another program"));

        var trends = await HandleAsync();

        trends.ClearPending.ShouldBeTrue();
        trends.StoreUnreadable.ShouldBeFalse();
        ShouldHaveNoSeries(trends);
        await _store.DidNotReceive().ReadAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_MarkerAppearsDuringTheRead_ShowsNothing()
    {
        _store.ReadClearMarkerAsync(Arg.Any<CancellationToken>()).Returns(NoMarker, Marker);

        var trends = await HandleAsync();

        trends.ClearPending.ShouldBeTrue();
        ShouldHaveNoSeries(trends);
    }

    [Fact]
    public async Task Handle_ConsentWithdrawnDuringTheRead_ShowsNothing()
    {
        _store.ReadAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            _consent.StateOf(ConsentKinds.UsageHistory).Returns(ConsentState.Withdrawn);
            return Read(SnapshotHealth.Ok);
        });

        var trends = await HandleAsync();

        trends.UsageHistory.ShouldBe("withdrawn");
        ShouldHaveNoSeries(trends);
    }

    [Theory]
    [InlineData(ConsentState.RecordMissing)]
    [InlineData(ConsentState.RecordUnreadable)]
    [InlineData(ConsentState.NotAsked)]
    [InlineData(ConsentState.Withdrawn)]
    [InlineData(ConsentState.Declined)]
    public async Task Handle_StateWithoutHistory_DoesNotReadTheRows(ConsentState state)
    {
        _consent.StateOf(ConsentKinds.UsageHistory).Returns(state);
        _store.ReadAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new IOException("held by another program"));

        var trends = await HandleAsync();

        trends.UsageHistory.ShouldBe(ConsentLabels.Of(state));
        trends.StoreUnreadable.ShouldBeFalse();
        ShouldHaveNoSeries(trends);
        await _store.DidNotReceive().ReadAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_Today_IsTheLocalDateOfTheClock()
    {
        // 23:30 UTC on the 20th is the 21st in the zone of the clock: the week of the 21st is then listed.
        var trends = await HandleAsync(new FixedClock(new DateTimeOffset(2026, 12, 20, 23, 30, 0, TimeSpan.Zero), TimeSpan.FromHours(2)));

        trends.Sources.Single().Weeks.Select(w => w.Week).ShouldBe(["2026-W51", "2026-W52"]);
    }

    [Theory]
    [InlineData("2026-13-01", null, null, null)]
    [InlineData("01-12-2026", null, null, null)]
    [InlineData(null, "yesterday", null, null)]
    [InlineData("2026-12-02", "2026-12-01", null, null)]
    [InlineData(null, null, "cursor", null)]
    [InlineData(null, null, null, "abc")]
    [InlineData(null, null, null, "zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    public void Validate_BadInput_GivesAMessage(string? from, string? to, string? source, string? project)
    {
        new GetTrendsQuery(from, to, source, project).Validate().ShouldNotBeNull();
    }

    [Fact]
    public void Validate_GoodInput_Passes()
    {
        new GetTrendsQuery("2026-11-30", "2026-12-06", "Claude", new string('A', 64)).Validate().ShouldBeNull();
        new GetTrendsQuery().Validate().ShouldBeNull();
    }

    [Theory]
    [InlineData("2026-12-01", "2026-12-01", "from must be a Monday.")]
    [InlineData("2026-12-01", "2026-12-06", "from must be a Monday.")]
    [InlineData("2026-12-06", null, "from must be a Monday.")]
    [InlineData("2026-11-30", "2026-12-05", "to must be a Sunday.")]
    [InlineData(null, "2026-12-07", "to must be a Sunday.")]
    public void Validate_NotAWholeWeek_NamesTheBound(string? from, string? to, string message)
    {
        new GetTrendsQuery(from, to).Validate().ShouldBe(message);
    }

    [Theory]
    [InlineData("2026-11-30", "2026-12-06")]
    [InlineData("2026-11-30", "2026-12-20")]
    [InlineData("2026-11-30", null)]
    [InlineData(null, "2026-12-06")]
    public void Validate_WholeWeeksOrNoBound_Passes(string? from, string? to)
    {
        new GetTrendsQuery(from, to).Validate().ShouldBeNull();
    }

    [Fact]
    public void Validate_MondayAfterTheSunday_SaysFromMustNotBeAfterTo()
    {
        // Both days pass the week rule, so only the order check can reject this range.
        new GetTrendsQuery("2026-12-07", "2026-12-06").Validate().ShouldBe("from must not be after to.");
    }

    private static void ShouldHaveNoSeries(TrendsDto trends)
    {
        trends.Sources.ShouldBeEmpty();
        trends.Projects.ShouldBeEmpty();
        trends.SessionsWithoutProjectName.ShouldBeEmpty();
    }

    private static SnapshotRead Read(SnapshotHealth health) => new(
        [
            new ContributionRecord
            {
                ContributionId = "c1",
                Source = "claude",
                SessionId = "s1",
                Day = new DateOnly(2026, 12, 16),
                ProjectHash = new string('a', 64),
                SaltId = "salt",
                ReadKind = ReadKind.Complete,
                SchemaVersion = 1,
            },
        ],
        [],
        health);

    private ValueTask<TrendsDto> HandleAsync(TimeProvider? clock = null) =>
        new GetTrendsQueryHandler(
                _store, _consent, _held, _index,
                clock ?? new FixedClock(new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.Zero), TimeSpan.Zero))
            .Handle(new GetTrendsQuery(), TestContext.Current.CancellationToken);

    [Fact]
    public async Task Handle_HistoryStopped_SaysSoAndGivesNoFigures()
    {
        _consent.IsStopped(ConsentKinds.UsageHistory).Returns(true);

        var trends = await new GetTrendsQueryHandler(_store, _consent, _held, _index, new FixedClock(DateTimeOffset.UnixEpoch, TimeSpan.Zero))
            .Handle(new GetTrendsQuery(), TestContext.Current.CancellationToken);

        trends.Stopped.ShouldBeTrue();
        trends.Projects.ShouldBeEmpty();
        trends.SessionsWithoutProjectName.ShouldBeEmpty();
    }

    private sealed class FixedClock(DateTimeOffset now, TimeSpan offset) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;

        public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.CreateCustomTimeZone("test", offset, "test", "test");
    }
}
