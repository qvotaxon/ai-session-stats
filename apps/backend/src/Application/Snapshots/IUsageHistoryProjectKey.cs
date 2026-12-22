using System.Threading;
using System.Threading.Tasks;

namespace SessionInsights.Application.Snapshots;

/// <summary>What the user's action "start a new project key" did.</summary>
public enum NewProjectKeyResult
{
    /// <summary>A new salt (a new <c>saltId</c>) was written. Both Clear-watermark copies are kept as far as either still existed.</summary>
    Created,

    /// <summary><c>usage-history</c> is not given. Nothing was written.</summary>
    NotGiven,

    /// <summary>A salt exists and can be read: there is no project key to replace. Nothing was written.</summary>
    SaltPresent,

    /// <summary><c>salt.json</c> exists but cannot be read. Replacing it would end the link between stored rows and their projects for good, so nothing was written.</summary>
    SaltUnreadable,

    /// <summary><c>cleared.json</c> exists but cannot be read. A new salt would risk bringing back what the user cleared, so nothing was written.</summary>
    WatermarkUnreadable,

    /// <summary>A Clear is unfinished (its marker exists). Nothing was written; the next start finishes the Clear.</summary>
    ClearPending,

    /// <summary>The user-only access rule of <c>snapshots/</c> could not be applied. Nothing was written.</summary>
    FolderNotRestricted,

    /// <summary>A file could not be written. The store stays paused; a retry is safe.</summary>
    Failed,
}

/// <summary>
/// The user's action "start a new project key" (ADR-0008, "The salt"): while <c>usage-history</c> is given and <c>salt.json</c> is
/// missing, it writes a new salt without a withdrawal. It changes no consent answer, deletes nothing and keeps the Clear
/// watermark. It runs only when called.
/// </summary>
public interface IUsageHistoryProjectKey
{
    Task<NewProjectKeyResult> StartNewProjectKeyAsync(CancellationToken cancellationToken);
}
