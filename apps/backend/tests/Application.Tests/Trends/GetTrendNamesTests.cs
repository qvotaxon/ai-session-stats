using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.Trends;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.Trends;

public sealed class GetTrendNamesTests
{
    private static readonly ClearMarkerRead NoMarker = new(ClearMarkerState.Missing, null);
    private static readonly ClearMarkerRead Marker = new(ClearMarkerState.Ok, DateTimeOffset.UnixEpoch);

    private readonly ISnapshotStore _store = Substitute.For<ISnapshotStore>();
    private readonly IConsentService _consent = Substitute.For<IConsentService>();

    public GetTrendNamesTests()
    {
        _store.ReadClearMarkerAsync(Arg.Any<CancellationToken>()).Returns(NoMarker);
        _store.ReadAsync(Arg.Any<CancellationToken>()).Returns(Read(SnapshotHealth.Ok));
        _consent.StateOf(ConsentKinds.UsageHistory).Returns(ConsentState.Given);
        _consent.StateOf(ConsentKinds.AgentNames).Returns(ConsentState.Given);
    }

    [Theory]
    [InlineData(ConsentState.Given, "given")]
    [InlineData(ConsentState.NewTextPending, "new-text-pending")]
    [InlineData(ConsentState.NewTextDeclined, "new-text-declined")]
    public async Task Handle_StateWithNames_ReturnsThem(ConsentState state, string label)
    {
        _consent.StateOf(ConsentKinds.AgentNames).Returns(state);

        var names = await HandleAsync();

        names.UsageHistory.ShouldBe("given");
        names.AgentNames.ShouldBe(label);
        names.Sources.Single().Kinds[0].Names!.Single().Name.ShouldBe("release-notes");
    }

    [Theory]
    [InlineData(ConsentState.Given, ConsentState.NotAsked)]
    [InlineData(ConsentState.Given, ConsentState.Declined)]
    [InlineData(ConsentState.Given, ConsentState.Withdrawn)]
    [InlineData(ConsentState.Given, ConsentState.RecordMissing)]
    [InlineData(ConsentState.Given, ConsentState.RecordUnreadable)]
    [InlineData(ConsentState.Declined, ConsentState.Given)]
    [InlineData(ConsentState.Withdrawn, ConsentState.Given)]
    [InlineData(ConsentState.RecordMissing, ConsentState.Given)]
    public async Task Handle_StateWithoutNames_DoesNotReadTheRows(ConsentState history, ConsentState agentNames)
    {
        _consent.StateOf(ConsentKinds.UsageHistory).Returns(history);
        _consent.StateOf(ConsentKinds.AgentNames).Returns(agentNames);
        _store.ReadAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new IOException("held by another program"));

        var names = await HandleAsync();

        names.StoreUnreadable.ShouldBeFalse();
        names.Sources.ShouldBeEmpty();
        await _store.DidNotReceive().ReadAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_MarkerPresent_NeverReadsTheRows()
    {
        _store.ReadClearMarkerAsync(Arg.Any<CancellationToken>()).Returns(Marker);
        _store.ReadAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new IOException("held by another program"));

        var names = await HandleAsync();

        names.ClearPending.ShouldBeTrue();
        names.StoreUnreadable.ShouldBeFalse();
        names.Sources.ShouldBeEmpty();
        await _store.DidNotReceive().ReadAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_MarkerAppearsDuringTheRead_ShowsNothing()
    {
        _store.ReadClearMarkerAsync(Arg.Any<CancellationToken>()).Returns(NoMarker, Marker);

        var names = await HandleAsync();

        names.ClearPending.ShouldBeTrue();
        names.Sources.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(ConsentKinds.UsageHistory)]
    [InlineData(ConsentKinds.AgentNames)]
    public async Task Handle_ConsentWithdrawnDuringTheRead_ShowsNothing(string kind)
    {
        _store.ReadAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            _consent.StateOf(kind).Returns(ConsentState.Withdrawn);
            return Read(SnapshotHealth.Ok);
        });

        (await HandleAsync()).Sources.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(SnapshotHealth.IndexUnreadable)]
    [InlineData(SnapshotHealth.JournalUnreadable)]
    public async Task Handle_StoreUnreadable_NoNames(SnapshotHealth health)
    {
        _store.ReadAsync(Arg.Any<CancellationToken>()).Returns(Read(health));

        var names = await HandleAsync();

        names.StoreUnreadable.ShouldBeTrue();
        names.Sources.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(ConsentState.Given, true)]
    [InlineData(ConsentState.NotAsked, false)]
    public async Task Handle_NamesStopped_SaysSoOnlyWhenNamesWereGiven(ConsentState names, bool stopped)
    {
        _consent.StateOf(ConsentKinds.UsageHistory).Returns(ConsentState.Given);
        _consent.StateOf(ConsentKinds.AgentNames).Returns(names);
        _consent.IsStopped(ConsentKinds.AgentNames).Returns(true);

        var result = await HandleAsync();

        result.Stopped.ShouldBe(stopped);
        result.Sources.ShouldBeEmpty();
    }

    [Fact]
    public void Validate_SameRulesAsTrends()
    {
        new GetTrendNamesQuery("yesterday").Validate().ShouldNotBeNull();
        new GetTrendNamesQuery("2026-12-02", "2026-12-01").Validate().ShouldNotBeNull();
        new GetTrendNamesQuery(Source: "cursor").Validate().ShouldNotBeNull();
        new GetTrendNamesQuery(Project: "app").Validate().ShouldNotBeNull();
        new GetTrendNamesQuery("2026-12-01").Validate().ShouldNotBeNull();
        new GetTrendNamesQuery(To: "2026-12-05").Validate().ShouldNotBeNull();
        new GetTrendNamesQuery("2026-11-30", "2026-12-06", "Claude", new string('A', 64)).Validate().ShouldBeNull();
    }

    private static SnapshotRead Read(SnapshotHealth health) => new(
        [
            new ContributionRecord
            {
                ContributionId = "c1",
                Source = "claude",
                SessionId = "s1",
                Day = new DateOnly(2026, 12, 16),
                SkillInvocations = 1,
                ProjectHash = new string('a', 64),
                SaltId = "salt",
                ReadKind = ReadKind.Complete,
                SchemaVersion = 1,
            },
        ],
        [new NameRecord("c1", "skill", "release-notes", 1)],
        health);

    private ValueTask<TrendNamesDto> HandleAsync() =>
        new GetTrendNamesQueryHandler(_store, _consent, TimeProvider.System)
            .Handle(new GetTrendNamesQuery(To: "2026-12-31"), TestContext.Current.CancellationToken);
}
