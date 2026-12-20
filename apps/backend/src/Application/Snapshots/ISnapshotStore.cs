using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace SessionInsights.Application.Snapshots;

/// <summary>
/// The store of usage-history rows (ADR-0008). This is the contract that the writer and the readers share; the
/// implementation is separate work, and nothing is written until it exists and consent is given.
/// </summary>
public interface ISnapshotStore
{
    /// <summary>
    /// Reconciles a batch: a row of a complete read replaces the stored row, a row of an incomplete read never lowers one, a
    /// row not in the batch is not touched. <paramref name="names"/> are written only under the <c>agent-names</c> consent.
    /// </summary>
    Task UpsertAsync(IReadOnlyList<ContributionRecord> contributions, IReadOnlyList<NameRecord> names, CancellationToken cancellationToken);
}
