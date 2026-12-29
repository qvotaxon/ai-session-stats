using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Sessions;

namespace SessionInsights.Infrastructure.Insights;

/// <summary>
/// One pass that stores the per-prompt records of the sessions that are new or changed (#254). It asks the store's gate before it
/// reads any session, holds back a session with a skipped line or with a file written inside the active window (ADR-0008,
/// amendment of #544; ADR-0021 item 4), and remembers in memory what it wrote. It logs counts only. Not thread safe: the one
/// writer loop calls it.
/// </summary>
internal sealed class PromptRecordPass
{
    private readonly PromptRecordStore store;
    private readonly ISessionIndex index;
    private readonly IExcludedSessionList excludedList;
    private readonly IEnumerable<ISessionSourceReader> readers;
    private readonly IFileSystem fs;
    private readonly TimeProvider clock;
    private readonly ILogger<PromptRecordPass> logger;
    private readonly Dictionary<(string Source, string Id), Session> written = [];
    private int consentChanged;

    public PromptRecordPass(
        PromptRecordStore store,
        ISessionIndex index,
        IExcludedSessionList excludedList,
        IEnumerable<ISessionSourceReader> readers,
        IFileSystem fs,
        IInsightsConsent answers,
        TimeProvider clock,
        ILogger<PromptRecordPass> logger)
    {
        this.store = store;
        this.index = index;
        this.excludedList = excludedList;
        this.readers = readers;
        this.fs = fs;
        this.clock = clock;
        this.logger = logger;

        // A withdrawal and a new answer between two passes can both go unseen by the gate, so the handler only raises a flag.
        answers.Changed += _ => Interlocked.Exchange(ref consentChanged, 1);
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (store is not null)
        {
            return;
        }

        if (Interlocked.Exchange(ref consentChanged, 0) == 1)
        {
            written.Clear();
        }

        if (store.Gate() is not null)
        {
            written.Clear();
            return;
        }

        var listed = await index.GetAllAsync(cancellationToken).ConfigureAwait(false);

        // Throws when the recorded ids cannot be read, and then nothing is written.
        var excluded = (await excludedList.GetExcludedAsync(cancellationToken).ConfigureAwait(false))
            .Select(e => (e.Source.ToLowerInvariant(), e.SessionId.ToLowerInvariant()))
            .ToHashSet();

        var present = listed.Select(Key).ToHashSet();
        foreach (var gone in written.Keys.Where(key => !present.Contains(key)).ToList())
        {
            written.Remove(gone);
        }

        var skipped = 0;
        var changed = new List<Session>();
        foreach (var session in listed)
        {
            var key = Key(session);
            if (excluded.Contains((key.Source, key.Id.ToLowerInvariant())) || (written.TryGetValue(key, out var last) && ReferenceEquals(last, session)))
            {
                continue;
            }

            if (session.HasSkippedLines)
            {
                skipped++;
                continue;
            }

            changed.Add(session);
        }

        if (skipped > 0)
        {
            logger.LogDebug("Prompt record pass: {Skipped} sessions held back for a skipped line", skipped);
        }

        var settled = Settled(changed);
        if (settled.Count == 0)
        {
            return;
        }

        var result = await store.BackfillAsync(new IndexedPromptReader(settled, clock.LocalTimeZone), cancellationToken).ConfigureAwait(false);
        if (result != InsightsWriteResult.Written)
        {
            written.Clear();
            logger.LogInformation("Prompt record pass: the write of {Sessions} sessions was refused ({Outcome})", settled.Count, result);
            return;
        }

        foreach (var session in settled)
        {
            written[Key(session)] = session;
        }

        logger.LogInformation(
            "Prompt record pass: {Sessions} sessions written, {Skipped} held back for a skipped line, {Fallbacks} prompts with a context size from the fallback",
            settled.Count,
            skipped,
            settled.Sum(s => IndexedPromptReader.Stored(s).Count(p => p.ContextFromFallback)));
    }

    private static (string Source, string Id) Key(Session session) => (IndexedPromptReader.SourceOf(session), session.Id);

    // Judged at each pass from the files as they are now, not from Session.EndedAt, which was fixed when the session was parsed.
    // A session whose transcript is no longer found is left out as well.
    private List<Session> Settled(List<Session> sessions)
    {
        if (sessions.Count == 0)
        {
            return sessions;
        }

        var now = clock.GetUtcNow();
        var wanted = sessions.Select(Key).ToHashSet();
        var settled = new HashSet<(string, string)>();
        foreach (var reader in readers)
        {
            var source = reader.Source.ToString().ToLowerInvariant();
            foreach (var group in reader.Discover())
            {
                if (wanted.Contains((source, group.SessionId)) && IsSettled(group, now))
                {
                    settled.Add((source, group.SessionId));
                }
            }
        }

        return [.. sessions.Where(s => settled.Contains(Key(s)))];
    }

    private bool IsSettled(SessionFileGroup group, DateTimeOffset now) =>
        group.Files.All(f => now - new DateTimeOffset(fs.File.GetLastWriteTimeUtc(f), TimeSpan.Zero) >= SessionActivity.ActiveWindow);
}
