using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.UsageHistory;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.UsageHistory;

/// <summary>The order of reads of the usage history read is the handler's only logic (#554, D3), so the ports are substitutes.</summary>
public sealed class GetUsageHistoryTests
{
    private static readonly ClearMarkerRead NoMarker = new(ClearMarkerState.Missing, null);
    private static readonly ClearMarkerRead Marker = new(ClearMarkerState.Ok, DateTimeOffset.UnixEpoch);
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    private readonly ISnapshotStore _store = Substitute.For<ISnapshotStore>();
    private readonly IConsentService _consent = Substitute.For<IConsentService>();
    private readonly IConsentGate _gate = Substitute.For<IConsentGate>();
    private readonly IHeldSessionCount _held = Substitute.For<IHeldSessionCount>();
    private readonly IUsageHistoryFiles _files = Substitute.For<IUsageHistoryFiles>();

    private readonly IExcludedSessions _excluded = Substitute.For<IExcludedSessions>();

    [Theory]
    [InlineData(ConsentState.Given, true)]
    [InlineData(ConsentState.NewTextPending, true)]
    [InlineData(ConsentState.NewTextDeclined, true)]
    [InlineData(ConsentState.NotAsked, false)]
    [InlineData(ConsentState.Declined, false)]
    [InlineData(ConsentState.Withdrawn, false)]
    [InlineData(ConsentState.RecordMissing, false)]
    [InlineData(ConsentState.RecordUnreadable, false)]
    public async Task UsageHistoryGet_ExcludedSessionsUnreadable_SaidOnlyWhileGiven(ConsentState state, bool expected)
    {
        _consent.StateOf(ConsentKinds.UsageHistory).Returns(state);
        _excluded.List().Throws(new IOException());

        var dto = await HandleAsync();

        dto.ExcludedSessionsUnreadable.ShouldBe(expected);
        dto.StoreUnreadable.ShouldBeFalse();
    }

    [Fact]
    public async Task UsageHistoryGet_ExcludedSessionsReadable_FlagFalse() =>
        (await HandleAsync()).ExcludedSessionsUnreadable.ShouldBeFalse();

    [Fact]
    public async Task UsageHistoryGet_ExcludedSessionsUnreadableWithClearPending_FlagFalse()
    {
        _store.ReadClearMarkerAsync(Arg.Any<CancellationToken>()).Returns(Marker);
        _excluded.List().Throws(new IOException());

        (await HandleAsync()).ExcludedSessionsUnreadable.ShouldBeFalse();
    }

    public GetUsageHistoryTests()
    {
        _store.ReadClearMarkerAsync(Arg.Any<CancellationToken>()).Returns(NoMarker);
        _store.ReadAsync(Arg.Any<CancellationToken>()).Returns(Read(SnapshotHealth.Ok));
        _store.GetProjectHasherAsync(Arg.Any<CancellationToken>()).Returns(new ProjectHasher("salt-1", [1, 2, 3, 4]));
        _store.ReadClearedAtAsync(Arg.Any<CancellationToken>()).Returns(new ClearedAtRead(ClearedAtState.Ok, Start));
        _consent.StateOf(ConsentKinds.UsageHistory).Returns(ConsentState.Given);
        _consent.StateOf(ConsentKinds.AgentNames).Returns(ConsentState.NotAsked);
        _gate.IsGiven(ConsentKinds.UsageHistory).Returns(true);
        _held.Count.Returns((int?)null);
        _files.Read().Returns(Facts());
    }

    [Fact]
    public async Task UsageHistoryGet_StoreUnreadable_FlagTrueSummaryReturned()
    {
        _store.ReadAsync(Arg.Any<CancellationToken>()).Returns(Read(SnapshotHealth.IndexUnreadable));

        var dto = await HandleAsync();

        dto.StoreUnreadable.ShouldBeTrue();
        dto.ClearPending.ShouldBeFalse();
        dto.Summary.ShouldNotBeNull().Rows.ShouldBe(1);
        dto.Summary.Bytes.ShouldBe(4096);
    }

    [Theory]
    [InlineData(typeof(IOException), false)]
    [InlineData(typeof(IOException), true)]
    [InlineData(typeof(UnauthorizedAccessException), false)]
    public async Task UsageHistoryGet_ReadThrows_StillAnswersClearPendingFolderAndStates(Type exception, bool markerAppears)
    {
        _store.ReadAsync(Arg.Any<CancellationToken>()).ThrowsAsync((Exception)Activator.CreateInstance(exception)!);
        _store.ReadClearMarkerAsync(Arg.Any<CancellationToken>()).Returns(NoMarker, markerAppears ? Marker : NoMarker);

        var dto = await HandleAsync();

        dto.ClearPending.ShouldBe(markerAppears);
        dto.StoreUnreadable.ShouldBeFalse();
        dto.UsageHistory.ShouldBe("given");
        dto.AgentNames.ShouldBe("not-asked");
        dto.DataFolder.ShouldBe("data-root");
        if (!markerAppears)
        {
            var summary = dto.Summary.ShouldNotBeNull();
            summary.Rows.ShouldBeNull();
            summary.Months.ShouldBeNull();
            summary.Bytes.ShouldBe(4096);
        }
    }

    [Fact]
    public async Task UsageHistoryGet_MarkerReadBeforeAndAfterRows()
    {
        _store.ReadClearMarkerAsync(Arg.Any<CancellationToken>()).Returns(NoMarker, Marker);

        var dto = await HandleAsync();

        await _store.Received(1).ReadAsync(Arg.Any<CancellationToken>());
        await _store.Received(2).ReadClearMarkerAsync(Arg.Any<CancellationToken>());
        dto.ClearPending.ShouldBeTrue();
        dto.Summary.ShouldBeNull();
        dto.AsideConsentFiles.ShouldBeNull();
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task UsageHistoryGet_MarkerReadThrows_ClearPendingTrue(Type exception)
    {
        _store.ReadClearMarkerAsync(Arg.Any<CancellationToken>()).ThrowsAsync((Exception)Activator.CreateInstance(exception)!);

        var dto = await HandleAsync();

        await _store.DidNotReceive().ReadAsync(Arg.Any<CancellationToken>());
        dto.ClearPending.ShouldBeTrue();
        dto.StoreUnreadable.ShouldBeFalse();
        dto.Summary.ShouldBeNull();
        dto.DataFolder.ShouldBe("data-root");
    }

    [Fact]
    public async Task UsageHistoryGet_ClearPending_SkipsReadAndCarriesNoFigures()
    {
        _store.ReadClearMarkerAsync(Arg.Any<CancellationToken>()).Returns(Marker);
        _held.Count.Returns(3);
        _files.Read().Returns(Facts([new AsideFileFact("consents.unreadable-20261220T101500Z.json", 812)]));

        var dto = await HandleAsync();

        await _store.DidNotReceive().ReadAsync(Arg.Any<CancellationToken>());
        dto.ClearPending.ShouldBeTrue();
        dto.Summary.ShouldBeNull();
        dto.AsideConsentFiles.ShouldBeNull();
        dto.HeldSessions.ShouldBeNull();
        JsonSerializer.Serialize(dto, JsonSerializerOptions.Web).ShouldNotContain("heldSessions");
        dto.DataFolder.ShouldBe("data-root");
    }

    [Theory]
    [InlineData(ConsentState.RecordMissing)]
    [InlineData(ConsentState.RecordUnreadable)]
    [InlineData(ConsentState.NotAsked)]
    [InlineData(ConsentState.Withdrawn)]
    [InlineData(ConsentState.Given)]
    [InlineData(ConsentState.NewTextPending)]
    [InlineData(ConsentState.NewTextDeclined)]
    [InlineData(ConsentState.Declined)]
    public async Task UsageHistoryGet_SummaryInEveryConsentState(ConsentState state)
    {
        _consent.StateOf(ConsentKinds.UsageHistory).Returns(state);

        var dto = await HandleAsync();

        await _store.Received(1).ReadAsync(Arg.Any<CancellationToken>());
        dto.Summary.ShouldNotBeNull().Rows.ShouldBe(1);
        dto.ClearPending.ShouldBeFalse();
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task UsageHistoryGet_ClearedAtReadThrows_AvailabilityNotRefusedByIt(Type exception)
    {
        _store.ReadClearedAtAsync(Arg.Any<CancellationToken>()).ThrowsAsync((Exception)Activator.CreateInstance(exception)!);
        _files.Read().Returns(Facts(salt: false));
        _store.GetProjectHasherAsync(Arg.Any<CancellationToken>()).Returns((ProjectHasher?)null);

        var dto = await HandleAsync();

        dto.ProjectKey.ShouldBe("missing");
        dto.Actions.NewProjectKey.ShouldBe(new ActionAvailabilityDto(true, null));
    }

    [Fact]
    public async Task UsageHistoryGet_ClearedAtUnreadable_RefusesTheNewKey()
    {
        _store.ReadClearedAtAsync(Arg.Any<CancellationToken>()).Returns(new ClearedAtRead(ClearedAtState.Unreadable, null));
        _files.Read().Returns(Facts(salt: false));
        _store.GetProjectHasherAsync(Arg.Any<CancellationToken>()).Returns((ProjectHasher?)null);

        (await HandleAsync()).Actions.NewProjectKey.ShouldBe(new ActionAvailabilityDto(false, UsageHistoryCodes.ClearTimeUnreadable));
    }

    [Fact]
    public async Task UsageHistoryGet_GateClosedWhileGiven_NewKeyRefusedAsNotRecording()
    {
        _gate.IsGiven(ConsentKinds.UsageHistory).Returns(false);
        _files.Read().Returns(Facts(salt: false));
        _store.GetProjectHasherAsync(Arg.Any<CancellationToken>()).Returns((ProjectHasher?)null);

        var dto = await HandleAsync();

        dto.UsageHistory.ShouldBe("given");
        dto.Actions.NewProjectKey.ShouldBe(new ActionAvailabilityDto(false, UsageHistoryCodes.HistoryNotRecording));
    }

    [Fact]
    public async Task UsageHistoryGet_UnreadableSalt_ProjectKeyUnreadable()
    {
        _store.GetProjectHasherAsync(Arg.Any<CancellationToken>()).Returns((ProjectHasher?)null);

        (await HandleAsync()).ProjectKey.ShouldBe("unreadable");
    }

    [Fact]
    public async Task UsageHistoryGet_HeldSessions_AbsentBeforeFirstPass()
    {
        var dto = await HandleAsync();

        dto.HeldSessions.ShouldBeNull();
        JsonSerializer.Serialize(dto, JsonSerializerOptions.Web).ShouldNotContain("heldSessions");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task UsageHistoryGet_HeldSessions_CountAfterPass(int count)
    {
        _held.Count.Returns(count);

        (await HandleAsync()).HeldSessions.ShouldBe(count);
    }

    private static UsageHistoryFileFacts Facts(IReadOnlyList<AsideFileFact>? aside = null, bool salt = true) =>
        new(
            [new ConsentAnswer(ConsentAction.Give, 1, Start)],
            [],
            aside ?? [],
            4096,
            false,
            salt,
            true,
            "data-root",
            new FolderFlags(false, false, false, false));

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

    private ValueTask<UsageHistoryDto> HandleAsync() =>
        new GetUsageHistoryQueryHandler(_store, _consent, _gate, _held, _files, _excluded, ConsentCatalogue.Default)
            .Handle(new GetUsageHistoryQuery(), TestContext.Current.CancellationToken);
}
