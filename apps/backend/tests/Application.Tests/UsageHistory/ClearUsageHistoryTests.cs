using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.UsageHistory;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.UsageHistory;

/// <summary>The marker is read only on a failed Clear, and the answer comes from the pure <c>ClearAnswer</c> (#554, D6).</summary>
public sealed class ClearUsageHistoryTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    private readonly IUsageHistoryClear _clear = Substitute.For<IUsageHistoryClear>();
    private readonly ISnapshotStore _store = Substitute.For<ISnapshotStore>();
    private readonly IUsageHistoryFiles _files = Substitute.For<IUsageHistoryFiles>();

    private static List<ConsentAnswer> Answers(string actions) =>
        [.. actions.Split(',', StringSplitOptions.RemoveEmptyEntries).Select((action, index) =>
            new ConsentAnswer(Enum.Parse<ConsentAction>(action, true), 1, Start.AddMinutes(index)))];

    private static ClearMarkerRead Marker(string state) => state switch
    {
        "ok" => new ClearMarkerRead(ClearMarkerState.Ok, Start),
        "unreadable" => new ClearMarkerRead(ClearMarkerState.Unreadable, null),
        _ => new ClearMarkerRead(ClearMarkerState.Missing, null),
    };

    private void GivenAnswers(string history) =>
        _files.Read().Returns(new UsageHistoryFileFacts(Answers(history), [], [], 0, false, true, true, "data-root", new FolderFlags(false, false, false, false)));

    private ValueTask<ResultDto> HandleAsync() =>
        new ClearUsageHistoryCommandHandler(_clear, _store, _files, NullLogger<ClearUsageHistoryCommandHandler>.Instance)
            .Handle(new ClearUsageHistoryCommand(), CancellationToken.None);

    [Theory]
    [InlineData("ok", "give", UsageHistoryCodes.ClearNotFinished)]
    [InlineData("unreadable", "give", UsageHistoryCodes.ClearNotFinished)]
    [InlineData("missing", "give,withdraw", UsageHistoryCodes.WithdrawalNotFinished)]
    [InlineData("missing", "give,withdraw,decline", UsageHistoryCodes.WithdrawalNotFinished)]
    [InlineData("ok", "give,withdraw", UsageHistoryCodes.WithdrawalNotFinished)]
    [InlineData("missing", "give,withdraw,give", UsageHistoryCodes.ClearFailed)]
    [InlineData("missing", "give", UsageHistoryCodes.ClearFailed)]
    public async Task ClearUsageHistory_Failed_ReadsMarkerAndAnswersAndThrowsConflictWithCode(string marker, string answers, string code)
    {
        _clear.ClearAsync(Arg.Any<CancellationToken>()).Returns(ClearResult.Failed);
        _store.ReadClearMarkerAsync(Arg.Any<CancellationToken>()).Returns(Marker(marker));
        GivenAnswers(answers);

        var thrown = await Should.ThrowAsync<ConflictException>(async () => await HandleAsync());

        thrown.Code.ShouldBe(code);
        await _store.Received(1).ReadClearMarkerAsync(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task ClearUsageHistory_MarkerReadThrows_NotFinished(Type exception)
    {
        _clear.ClearAsync(Arg.Any<CancellationToken>()).Returns(ClearResult.Failed);
        _store.ReadClearMarkerAsync(Arg.Any<CancellationToken>()).ThrowsAsync((Exception)Activator.CreateInstance(exception)!);
        GivenAnswers("give");

        var thrown = await Should.ThrowAsync<ConflictException>(async () => await HandleAsync());

        thrown.Code.ShouldBe(UsageHistoryCodes.ClearNotFinished);
    }

    [Fact]
    public async Task ClearUsageHistory_MarkerReadThrowsOtherException_Escapes()
    {
        _clear.ClearAsync(Arg.Any<CancellationToken>()).Returns(ClearResult.Failed);
        _store.ReadClearMarkerAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException());
        GivenAnswers("give");

        await Should.ThrowAsync<InvalidOperationException>(async () => await HandleAsync());
    }

    [Theory]
    [InlineData(ClearResult.Done, "done")]
    [InlineData(ClearResult.DoneWithoutAccessRule, "done-without-access-rule")]
    [InlineData(ClearResult.NothingToClear, "nothing-to-clear")]
    public async Task ClearUsageHistory_Done_ReadsNoMarker(ClearResult result, string expected)
    {
        _clear.ClearAsync(Arg.Any<CancellationToken>()).Returns(result);

        var answer = await HandleAsync();

        answer.Result.ShouldBe(expected);
        await _store.DidNotReceive().ReadClearMarkerAsync(Arg.Any<CancellationToken>());
        _files.DidNotReceive().Read();
    }

    [Fact]
    public async Task ClearUsageHistory_ConflictDetail_CarriesNoPathOrFileName()
    {
        _clear.ClearAsync(Arg.Any<CancellationToken>()).Returns(ClearResult.Failed);
        _store.ReadClearMarkerAsync(Arg.Any<CancellationToken>()).Returns(Marker("ok"));
        GivenAnswers("give");

        var thrown = await Should.ThrowAsync<ConflictException>(async () => await HandleAsync());

        thrown.Message.ShouldBe("The Clear is not finished.");
    }

    [Fact]
    public async Task ClearUsageHistory_MarkerReadThrows_LogsTypeNotException()
    {
        var logger = Substitute.For<ILogger<ClearUsageHistoryCommandHandler>>();
        logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
        _clear.ClearAsync(Arg.Any<CancellationToken>()).Returns(ClearResult.Failed);
        _store.ReadClearMarkerAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new IOException(@"C:\Users\someone\secret.json"));
        GivenAnswers("give");

        await Should.ThrowAsync<ConflictException>(async () =>
            await new ClearUsageHistoryCommandHandler(_clear, _store, _files, logger).Handle(new ClearUsageHistoryCommand(), CancellationToken.None));

        var call = logger.ReceivedCalls().Single(c => c.GetMethodInfo().Name == nameof(ILogger.Log));
        var args = call.GetArguments();
        args[3].ShouldBeNull("the exception object is never passed to the logger");
        args[2]!.ToString()!.ShouldNotContain("secret");
        args[2]!.ToString()!.ShouldContain(nameof(IOException));
    }
}
