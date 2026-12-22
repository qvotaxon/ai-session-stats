using System.Threading;
using System.Threading.Tasks;

namespace SessionInsights.Application.Snapshots;

/// <summary>What a Clear of the usage history did.</summary>
public enum ClearResult
{
    /// <summary>The Clear is complete: the watermark is durable and the stored rows, index and names are deleted.</summary>
    Done,

    /// <summary>As <see cref="Done"/>, but the user-only access rule of <c>snapshots/</c> or <c>consents.json</c> could not be re-applied; an erase does not depend on it.</summary>
    DoneWithoutAccessRule,

    /// <summary>There was nothing to clear and nothing was written.</summary>
    NothingToClear,

    /// <summary>A file could not be written or deleted. Nothing was deleted when the marker was not yet durable; otherwise the marker stays and a retry or the next start finishes the Clear.</summary>
    Failed,
}

/// <summary>The user's Clear of the usage history (ADR-0008, "The Clear"): works in every consent state, keeps the salt and the consent answers.</summary>
public interface IUsageHistoryClear
{
    Task<ClearResult> ClearAsync(CancellationToken cancellationToken);
}
