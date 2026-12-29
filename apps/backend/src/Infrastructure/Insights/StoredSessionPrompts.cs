using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Sessions;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.Trends;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Sessions;

namespace SessionInsights.Infrastructure.Insights;

/// <summary>
/// Serves the stored per-prompt records of a session whose transcript is gone (#254). The store itself refuses a read only while a
/// withdrawal is pending, which gives no rows and so null here; the other conditions are checked here: the consent state and a
/// pending delete, before and after the read; the exclusions; and that
/// discovery no longer finds the transcript. Those last two have limits: a transcript the link guard refuses, also on a read
/// error, counts as gone, and a session recognised as excluded only by its content (a report fork) is no longer recognised
/// once its transcript is gone.
/// </summary>
internal sealed class StoredSessionPrompts(
    IConsentService consent,
    IPromptRecordStore store,
    IExcludedSessionList excludedList,
    IEnumerable<ISessionSourceReader> readers,
    IFileSystem fs,
    IOptions<SessionInsightsOptions> options,
    TimeProvider clock,
    ILogger<StoredSessionPrompts> logger) : IStoredSessionPrompts
{
    public async Task<IReadOnlyList<StoredPrompt>?> ReadAsync(string sessionId, CancellationToken cancellationToken)
    {
        try
        {
            if (!MayServe())
            {
                return null;
            }

            var excluded = await excludedList.GetExcludedAsync(cancellationToken).ConfigureAwait(false);
            if (excluded.Any(e => Same(e.SessionId, sessionId)))
            {
                return null;
            }

            var cutoff = InsightsRetention.Cutoff(DateOnly.FromDateTime(clock.GetLocalNow().DateTime));
            foreach (var source in Enum.GetValues<SessionSource>())
            {
                var name = source.ToString().ToLowerInvariant();

                // No upper bound: a row is never too new to be the user's own.
                var read = await store.ReadAsync(name, new InsightsDayRange(cutoff, DateOnly.MaxValue), cancellationToken).ConfigureAwait(false);
                var rows = read.Rows.Where(row => Same(row.SessionId, sessionId)).OrderBy(row => row.PromptIndex).ToList();
                if (rows.Count == 0)
                {
                    continue;
                }

                // Checked again, because the consent may have changed during the read.
                return TranscriptMayExist(source, sessionId) || !MayServe()
                    ? null
                    : [.. rows.Select(row => new StoredPrompt(name, row.PromptIndex, row.Day, row.ContextTokens))];
            }

            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The type only: a file exception names a path.
            logger.LogWarning("The stored prompt records could not be served ({ExceptionType})", ex.GetType().Name);
            return null;
        }
    }

    private static bool Same(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private bool MayServe() =>
        TrendVisibility.ShowsHistory(consent.StateOf(InsightsConsentKinds.PromptRecords))
        && !fs.File.Exists(fs.Path.Combine(options.Value.ResolveDataRoot(), OwnInsightsFiles.PromptsDeleteMarkerFileName));

    // Discover() gives an empty list for a missing folder, which would read as "the transcript is gone", so the folder of the
    // rows' own CLI is looked at here. The folder of a CLI the user never used does not count.
    private bool TranscriptMayExist(SessionSource source, string sessionId)
    {
        var root = source == SessionSource.Claude ? options.Value.ResolveClaudeRoot() : options.Value.ResolveCopilotRoot();
        return !fs.Directory.Exists(root) || readers.Any(reader => reader.Discover().Any(group => Same(group.SessionId, sessionId)));
    }
}
