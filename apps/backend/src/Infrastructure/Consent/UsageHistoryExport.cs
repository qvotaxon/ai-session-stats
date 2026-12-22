using System;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Snapshots;

namespace SessionInsights.Infrastructure.Consent;

/// <summary>The export of what the usage history has stored (issue #553): see <see cref="IUsageHistoryExport"/>.</summary>
internal sealed class UsageHistoryExport(ISnapshotStore snapshots, TimeProvider clock) : IUsageHistoryExport
{
    /// <summary>The version of the export's own format; the rows keep their own <c>schemaVersion</c>.</summary>
    public const int SchemaVersion = 1;

    public async Task<JsonObject> BuildAsync(CancellationToken cancellationToken)
    {
        var read = await snapshots.ReadForExportAsync(export => export.Read, cancellationToken).ConfigureAwait(false);

        // A stable order: the store's own order depends on dictionary order. No field is derived from the rows (ADR-0029, item 7).
        var rows = read.Rows
            .OrderBy(r => r.Day)
            .ThenBy(r => r.ContributionId, StringComparer.Ordinal)
            .Select(r => JsonSerializer.SerializeToNode(r, SnapshotJson.Options));
        var names = read.Names
            .OrderBy(n => n.ContributionId, StringComparer.Ordinal)
            .ThenBy(n => n.Kind, StringComparer.Ordinal)
            .ThenBy(n => n.Name, StringComparer.Ordinal)
            .Select(n => JsonSerializer.SerializeToNode(n, SnapshotJson.Options));

        return new JsonObject
        {
            ["exportedAt"] = clock.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
            ["schemaVersion"] = SchemaVersion,
            ["consents"] = null,
            ["asideConsentFiles"] = new JsonArray(),
            ["rows"] = new JsonArray(rows.ToArray()),
            ["nameRows"] = new JsonArray(names.ToArray()),
            ["unreadableStoreFiles"] = new JsonArray(),
        };
    }
}
