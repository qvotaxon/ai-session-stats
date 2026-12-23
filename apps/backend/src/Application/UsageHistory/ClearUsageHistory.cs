using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Mediator;
using Microsoft.Extensions.Logging;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Application.UsageHistory;

/// <summary>The Clear of <c>DELETE /api/v1/usage-history</c> (#554, D6).</summary>
public sealed record ClearUsageHistoryCommand : ICommand<ResultDto>;

public sealed class ClearUsageHistoryCommandHandler(
    IUsageHistoryClear clear,
    ISnapshotStore store,
    IUsageHistoryFiles files,
    ILogger<ClearUsageHistoryCommandHandler> logger) : ICommandHandler<ClearUsageHistoryCommand, ResultDto>
{
    private static readonly ClearMarkerRead UnreadableMarker = new(ClearMarkerState.Unreadable, null);

    public async ValueTask<ResultDto> Handle(ClearUsageHistoryCommand command, CancellationToken cancellationToken)
    {
        var result = await clear.ClearAsync(cancellationToken);

        // Only a failed Clear needs to know why: the marker says whether it began, the answers say whether a withdrawal is recorded.
        var markerAfter = result == ClearResult.Failed ? await ReadMarkerAsync(cancellationToken) : null;
        var withdrawalRecorded = result == ClearResult.Failed && ClearAnswer.WithdrawalRecorded(files.Read().UsageHistoryAnswers);

        var answer = ClearAnswer.From(result, markerAfter, withdrawalRecorded);
        return answer switch
        {
            { Code: { } code, Detail: { } detail } => throw new ConflictException(detail, code),
            { Result: { } done } => new ResultDto(done),
            _ => throw new InvalidOperationException("A Clear answer holds a result or a refusal."),
        };
    }

    private async Task<ClearMarkerRead> ReadMarkerAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await store.ReadClearMarkerAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A marker that cannot be read counts as one that exists: the Clear is then reported as not finished, the safe reading.
            logger.LogWarning("The Clear marker could not be read after a failed Clear ({ExceptionType})", ex.GetType().Name);
            return UnreadableMarker;
        }
    }
}
