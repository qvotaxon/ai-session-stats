using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Infrastructure.Consent;

/// <summary>
/// The user's action "start a new project key" (issue #641): the whole of it runs as one body of the store's exclusive hold. It only
/// reads <c>consents.json</c> (for the Clear time its record holds) and never writes it, so no consent answer changes. The gate and
/// every other refusal belong to the store step, inside the lock; this flow checks nothing itself.
/// </summary>
internal sealed class UsageHistoryProjectKey(ConsentStore store, ISnapshotStore snapshots, ConsentStartupState? startup = null)
    : IUsageHistoryProjectKey
{
    public async Task<NewProjectKeyResult> StartNewProjectKeyAsync(CancellationToken cancellationToken)
    {
        // As the writer: nothing is stored before the consent start-up is done (#924).
        if (startup is { Finished: false })
        {
            return NewProjectKeyResult.NotGiven;
        }

        var result = NewProjectKeyResult.Failed;
        try
        {
            await snapshots.RunExclusiveAsync(
                steps =>
                {
                    // Load never renames an unreadable record aside; a record that cannot be read gives no Clear time here.
                    var record = store.Load();
                    result = steps.StartNewProjectKey(record.Health == ConsentFileHealth.Ok ? record.ClearedAt : null);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The store stays paused and nothing else changed; a retry is safe.
            return NewProjectKeyResult.Failed;
        }

        return result;
    }
}
