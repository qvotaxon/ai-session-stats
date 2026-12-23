using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Mediator;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Application.UsageHistory;

/// <summary>The download of <c>GET /api/v1/usage-history/export</c> (#554, D7): the bytes of the file and the name to save it as.</summary>
public sealed record UsageHistoryExportFile(byte[] Content, string FileName);

public sealed record ExportUsageHistoryQuery : IQuery<UsageHistoryExportFile>;

public sealed class ExportUsageHistoryQueryHandler(IUsageHistoryExport export, TimeProvider clock) : IQueryHandler<ExportUsageHistoryQuery, UsageHistoryExportFile>
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public async ValueTask<UsageHistoryExportFile> Handle(ExportUsageHistoryQuery query, CancellationToken cancellationToken)
    {
        JsonObject copy;
        try
        {
            copy = await export.BuildAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // No path and no file name: the answer says only that a file could not be read.
            throw new ConflictException("The copy could not be made. A file could not be read.", UsageHistoryCodes.ExportFailed);
        }

        // The name carries the local day of the user, not the UTC day (D7). The text is indented, ADR-0021 decision 8.
        var day = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var content = Encoding.UTF8.GetBytes(copy.ToJsonString(Indented));
        return new UsageHistoryExportFile(content, "usage-history-export-" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".json");
    }
}
