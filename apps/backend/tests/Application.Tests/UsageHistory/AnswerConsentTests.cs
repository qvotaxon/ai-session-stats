using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.UsageHistory;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.UsageHistory;

/// <summary>What the consent answer handler calls, and what it says when the call fails (#555). The rules themselves are pure.</summary>
public sealed class AnswerConsentTests
{
    private static readonly ConsentCatalogue Catalogue =
        new(new Dictionary<string, int> { [ConsentKinds.UsageHistory] = 1, [ConsentKinds.AgentNames] = 1 });

    private readonly IConsentService _consent = Substitute.For<IConsentService>();
    private readonly ISnapshotStore _store = Substitute.For<ISnapshotStore>();
    private readonly IUsageHistoryFiles _files = Substitute.For<IUsageHistoryFiles>();

    public AnswerConsentTests()
    {
        _consent.StateOf(Arg.Any<string>()).Returns(ConsentState.NotAsked);
        _store.ReadClearMarkerAsync(Arg.Any<CancellationToken>()).Returns(new ClearMarkerRead(ClearMarkerState.Missing, null));
        _store.ReadAsync(Arg.Any<CancellationToken>()).Returns(Rows(SnapshotHealth.Ok));
        _files.Read().Returns(new UsageHistoryFileFacts([], [], [], 2048, true, true, true, "data-root", new FolderFlags(false, false, false, false)));
    }

    private static SnapshotRead Rows(SnapshotHealth health) => new(
        [Row(new DateOnly(2026, 10, 2)), Row(new DateOnly(2026, 11, 3)), Row(new DateOnly(2026, 11, 4))],
        [new NameRecord("id", "agent", "name", 1), new NameRecord("id", "agent", "other", 1)],
        health);

    private static ContributionRecord Row(DateOnly day) => new()
    {
        ContributionId = "id", Source = "claude", SessionId = "s", Day = day, ProjectHash = "h", SaltId = "salt", ReadKind = default, SchemaVersion = 1,
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static AnswerConsentCommand Command(string action, string kind = ConsentKinds.UsageHistory) =>
        new(kind, action, 1, 1, "default-folder", "normal", "prompt", [new OwnSessionsChoiceDto("claude", "other-owner")]);

    private ValueTask<ConsentAnswerDto> HandleAsync(AnswerConsentCommand command) =>
        new AnswerConsentCommandHandler(_consent, _store, _files, Catalogue, NullLogger<AnswerConsentCommandHandler>.Instance)
            .Handle(command, Ct);

    private async Task<string?> RefusalAsync(AnswerConsentCommand command) =>
        (await Should.ThrowAsync<ConflictException>(async () => await HandleAsync(command))).Code;

    [Fact]
    public async Task Give_Done_PassesWhatWasShownAndDeletesNothing()
    {
        var answer = await HandleAsync(Command("give"));

        answer.Deleted.ShouldBeNull();
        await _consent.Received(1).GiveAsync(
            ConsentKinds.UsageHistory,
            Arg.Is<ConsentShown>(shown => shown!.Surface == ConsentSurface.Prompt && shown.Confirmation!.Kinds.Count == 1),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Decline_Done_Declines()
    {
        await HandleAsync(Command("decline"));

        await _consent.Received(1).DeclineAsync(ConsentKinds.UsageHistory, Arg.Any<ConsentShown>(), Arg.Any<CancellationToken>());
        await _consent.DidNotReceiveWithAnyArgs().GiveAsync(default!, default!, Ct);
    }

    [Fact]
    public async Task Decline_WhileGiven_WritesNothing()
    {
        _consent.StateOf(ConsentKinds.UsageHistory).Returns(ConsentState.Given);

        (await RefusalAsync(Command("decline"))).ShouldBe(UsageHistoryCodes.AlreadyGiven);

        await _consent.DidNotReceiveWithAnyArgs().DeclineAsync(default!, default!, Ct);
    }

    [Fact]
    public async Task Give_Refused_ThrowsTheCodeOfTheResult()
    {
        _consent.GiveAsync(default!, default!, Ct).ReturnsForAnyArgs(ConsentChangeResult.FolderConfirmationRequired);

        (await RefusalAsync(Command("give"))).ShouldBe(UsageHistoryCodes.FolderConfirmationRequired);
    }

    [Theory]
    [InlineData("give", typeof(IOException))]
    [InlineData("give", typeof(UnauthorizedAccessException))]
    [InlineData("decline", typeof(IOException))]
    public async Task GiveOrDecline_WriteFails_AnswerNotSaved(string action, Type exception)
    {
        var failure = (Exception)Activator.CreateInstance(exception)!;
        _consent.GiveAsync(default!, default!, Ct).ThrowsAsyncForAnyArgs(failure);
        _consent.DeclineAsync(default!, default!, Ct).ThrowsAsyncForAnyArgs(failure);

        (await RefusalAsync(Command(action))).ShouldBe(UsageHistoryCodes.AnswerNotSaved);
    }

    [Fact]
    public async Task Withdraw_History_AnswersTheCountsReadBeforeTheDelete()
    {
        var deleted = false;
        _consent.WithdrawAsync(default!, default, Ct).ReturnsForAnyArgs(_ =>
        {
            deleted = true;
            return ConsentChangeResult.Done;
        });
        _store.ReadAsync(Arg.Any<CancellationToken>()).Returns(_ => deleted ? new SnapshotRead([], [], SnapshotHealth.Ok) : Rows(SnapshotHealth.Ok));

        var answer = await HandleAsync(Command("withdraw"));

        answer.Deleted.ShouldBe(new ConsentDeletedDto(2, 3, 2048, 2));
        await _consent.Received(1).WithdrawAsync(ConsentKinds.UsageHistory, ConsentSurface.Prompt, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Withdraw_Names_CountsNameRowsOnly()
    {
        var answer = await HandleAsync(Command("withdraw", ConsentKinds.AgentNames));

        answer.Deleted.ShouldBe(new ConsentDeletedDto(0, 0, null, 2));
    }

    [Theory]
    [InlineData(SnapshotHealth.IndexUnreadable)]
    [InlineData(SnapshotHealth.JournalUnreadable)]
    public async Task Withdraw_StoreUnreadable_CountsAreNullNotZero(SnapshotHealth health)
    {
        _store.ReadAsync(Arg.Any<CancellationToken>()).Returns(Rows(health));

        (await HandleAsync(Command("withdraw"))).Deleted.ShouldBe(new ConsentDeletedDto(null, null, 2048, null));
    }

    [Fact]
    public async Task Withdraw_RowsCannotBeRead_CountsAreNullNotZero()
    {
        _store.ReadAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new IOException());

        (await HandleAsync(Command("withdraw"))).Deleted.ShouldBe(new ConsentDeletedDto(null, null, 2048, null));
    }

    [Fact]
    public async Task Withdraw_ClearNotFinished_EveryCountIsNull()
    {
        _store.ReadClearMarkerAsync(Arg.Any<CancellationToken>()).Returns(new ClearMarkerRead(ClearMarkerState.Ok, DateTimeOffset.UnixEpoch));

        (await HandleAsync(Command("withdraw"))).Deleted.ShouldBe(new ConsentDeletedDto(null, null, null, null));
        await _store.DidNotReceiveWithAnyArgs().ReadAsync(Ct);
    }

    [Theory]
    [InlineData(ConsentKinds.UsageHistory, ConsentState.Withdrawn, UsageHistoryCodes.WithdrawalNotFinished)]
    [InlineData(ConsentKinds.AgentNames, ConsentState.Withdrawn, UsageHistoryCodes.NamesWithdrawalNotFinished)]
    [InlineData(ConsentKinds.UsageHistory, ConsentState.Given, UsageHistoryCodes.WithdrawalNotSaved)]
    [InlineData(ConsentKinds.AgentNames, ConsentState.Given, UsageHistoryCodes.NamesWithdrawalNotSaved)]
    public async Task Withdraw_Fails_SaysWhetherItIsRecorded(string kind, ConsentState after, string code)
    {
        _consent.WithdrawAsync(default!, default, Ct).ThrowsAsyncForAnyArgs(new IOException("C:/secret"));
        _consent.StateOf(kind).Returns(after);

        var thrown = await Should.ThrowAsync<ConflictException>(async () => await HandleAsync(Command("withdraw", kind)));

        thrown.Code.ShouldBe(code);
        thrown.Message.ShouldNotContain("secret");
    }

    [Theory]
    [InlineData(ConsentRecordProblem.CannotOpen, UsageHistoryCodes.RecordCannotOpen)]
    [InlineData(ConsentRecordProblem.Newer, UsageHistoryCodes.RecordNewer)]
    public async Task Decline_RecordUnavailable_SaysWhich(ConsentRecordProblem problem, string code)
    {
        _consent.DeclineAsync(default!, default!, Ct).ThrowsAsyncForAnyArgs(new IOException("made up"));
        _consent.RecordProblem().Returns(problem);

        (await RefusalAsync(Command("decline"))).ShouldBe(code);
    }

    [Theory]
    [InlineData(ConsentKinds.UsageHistory, ConsentRecordProblem.CannotOpen, UsageHistoryCodes.WithdrawalNotSavedCannotOpen)]
    [InlineData(ConsentKinds.UsageHistory, ConsentRecordProblem.Newer, UsageHistoryCodes.WithdrawalNotSavedNewer)]
    [InlineData(ConsentKinds.AgentNames, ConsentRecordProblem.CannotOpen, UsageHistoryCodes.NamesWithdrawalNotSavedCannotOpen)]
    [InlineData(ConsentKinds.AgentNames, ConsentRecordProblem.Newer, UsageHistoryCodes.NamesWithdrawalNotSavedNewer)]
    public async Task Withdraw_RecordUnavailable_SaysWhich(string kind, ConsentRecordProblem problem, string code)
    {
        _consent.WithdrawAsync(default!, default, Ct).ThrowsAsyncForAnyArgs(new IOException("made up"));
        _consent.StateOf(kind).Returns(ConsentState.RecordUnreadable);
        _consent.RecordProblem().Returns(problem);

        (await RefusalAsync(Command("withdraw", kind))).ShouldBe(code);
    }

    [Fact]
    public async Task Withdraw_RecordNotWritten_AnswerNotSaved()
    {
        _consent.WithdrawAsync(default!, default, Ct).ReturnsForAnyArgs(ConsentChangeResult.FileNotRestricted);

        (await RefusalAsync(Command("withdraw"))).ShouldBe(UsageHistoryCodes.WithdrawalNotSaved);
    }
}
