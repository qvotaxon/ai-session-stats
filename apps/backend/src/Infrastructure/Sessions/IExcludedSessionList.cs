using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Infrastructure.Sessions;

/// <summary>
/// The sessions of the index snapshot that the filtered session list leaves out: excluded report forks, report forks and skill analysis
/// sessions (ADR-0002), and every recorded id, for both sources, with or without a transcript (#728). A session that is only held back
/// while a report run or skill analysis is active, or that cannot be parsed, is not in the snapshot, so a transient read failure never
/// removes stored usage history (#552, ADR-0008).
/// </summary>
internal interface IExcludedSessionList
{
    /// <summary>The source (lower case) and id of each excluded session, never a path or a name. Throws when the recorded ids cannot be read (#743).</summary>
    ValueTask<IReadOnlyList<SessionKeyRef>> GetExcludedAsync(CancellationToken cancellationToken);
}
