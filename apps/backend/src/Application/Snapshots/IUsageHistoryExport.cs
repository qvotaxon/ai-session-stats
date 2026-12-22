using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace SessionInsights.Application.Snapshots;

/// <summary>
/// The user's copy of everything the usage-history feature has stored (ADR-0021, decision 8; GDPR Articles 15 and 20): one plain JSON
/// object, built in memory from the data root of the user running the app. It writes nothing, holds no salt and no figure of its own
/// (ADR-0029, item 7), and works in every consent state.
/// </summary>
public interface IUsageHistoryExport
{
    /// <summary>Builds the copy. A store read that fails propagates as an exception; a partial copy is never returned as complete.</summary>
    Task<JsonObject> BuildAsync(CancellationToken cancellationToken);
}
