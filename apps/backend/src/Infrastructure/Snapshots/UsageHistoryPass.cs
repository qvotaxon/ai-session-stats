using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Sessions;

namespace SessionInsights.Infrastructure.Snapshots;

/// <summary>
/// One pass of the usage history writer (issue #551, ADR-0008): while <c>usage-history</c> is given, it parses the sessions of the
/// filtered session list that are new or changed, stamps the project hash and salt id, and upserts them as one batch. It keeps what
/// it learned in memory only, and logs counts only. Not thread safe: the one writer loop calls it.
/// </summary>
/// <remarks>
/// The memory (the last parse of each session, and the held sessions) belongs to one epoch: one salt id, one Clear watermark, and
/// <c>usage-history</c> given throughout. When any of these changes, the memory is dropped and the next pass parses every group, so
/// that sessions the new period has not stored yet are written into it.
/// </remarks>
internal sealed class UsageHistoryPass(
    ConsentStartupState startup,
    IConsentGate gate,
    ISnapshotStore store,
    ConsentStore consent,
    ISessionIndex index,
    IExcludedSessionList excludedList,
    IEnumerable<ISessionSourceReader> readers,
    IFileSystem fs,
    HeldSessionTracker tracker,
    TimeProvider clock,
    ILogger<UsageHistoryPass> logger)
{
    private readonly Dictionary<SessionKey, ParsedEntry> entries = [];
    private Epoch? epoch;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        // The start-up invariant of the consent layer first: a start-up that failed and returned normally must not be written next to.
        // A start that failed on a record that could not be used is done first, before anything is stored (#924).
        if (!await startup.TryFinishAsync(clock.GetUtcNow(), cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        if (!gate.IsGiven(ConsentKinds.UsageHistory))
        {
            DropEpoch();
            return;
        }

        var hasher = await store.GetProjectHasherAsync(cancellationToken).ConfigureAwait(false);
        if (hasher is null)
        {
            return;
        }

        // Taken before the watermark is read: a Clear that lands during the parse makes the batch older than the Clear, and the store refuses it.
        var builtAt = clock.GetUtcNow();
        var clearedRead = await store.ReadClearedAtAsync(cancellationToken).ConfigureAwait(false);
        var record = consent.Load();
        var watermark = ClearWatermark.Resolve(clearedRead, record);
        if (!watermark.Readable)
        {
            return;
        }

        // The names consent is read once: the epoch and the parse options both follow this instant, so a names answer that lands between
        // two reads cannot file a parse made with names off under an epoch that has names on. The store checks again inside its lock.
        var namesGivenAt = NamesGivenAt(record);
        var current = new Epoch(hasher.SaltId, watermark.At, namesGivenAt);
        if (epoch != current)
        {
            DropEpoch();
            epoch = current;
        }

        var listed = await index.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var wanted = listed.Select(s => KeyText(s.Source.ToString(), s.Id)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // The excluded list is a second call, so the index may have refreshed since the first: what it names is never written, whatever the
        // session list said. The store takes the excluded sessions out in one write, held or not; it writes nothing when none is stored.
        var excluded = await excludedList.GetExcludedAsync(cancellationToken).ConfigureAwait(false);
        wanted.ExceptWith(excluded.Select(e => KeyText(e.Source, e.SessionId)));
        if (excluded.Count > 0)
        {
            var removed = await store.RemoveSessionsAsync(excluded, cancellationToken).ConfigureAwait(false);
            if (removed != SnapshotStoreResult.Written)
            {
                logger.LogInformation("Usage history pass: removing {Excluded} excluded sessions was refused ({Outcome})", excluded.Count, removed);
            }
        }

        var options = new ParseOptions { Contributions = true, Names = namesGivenAt is not null, NotBefore = watermark.At };
        var now = clock.GetUtcNow();

        var discovered = new List<SessionKey>();
        var parsed = new List<ParsedSession>();
        foreach (var reader in readers)
        {
            var source = reader.Source.ToString().ToLowerInvariant();
            foreach (var group in reader.Discover())
            {
                if (!wanted.Contains(KeyText(source, group.SessionId)))
                {
                    continue;
                }

                var key = new SessionKey(source, group.SessionId);
                discovered.Add(key);
                var latestWrite = LatestWrite(group);
                entries.TryGetValue(key, out var entry);
                if (!ReparsePolicy.ShouldParse(entry, group.Signature, latestWrite, now, SessionActivity.ActiveWindow))
                {
                    continue;
                }

                // An unreadable session is not remembered, so that a sharing violation does not skip a finished session for good.
                var result = reader.ParseWithContributions(group, now, options);
                if (result is null || result.FilesRead.Count == 0)
                {
                    continue;
                }

                parsed.Add(new ParsedSession(key, group, result, latestWrite));
            }
        }

        var known = discovered.ToHashSet();
        foreach (var gone in entries.Keys.Where(k => !known.Contains(k)).ToList())
        {
            entries.Remove(gone);
        }

        var batchWritten = true;
        IReadOnlyList<HeldSession> held = [];
        if (parsed.Count > 0)
        {
            var upsert = await store.UpsertAsync(
                [.. parsed.SelectMany(p => Stamp(p, hasher))],
                options.Names ? [.. parsed.SelectMany(p => p.Result.Names ?? [])] : [],
                [.. parsed.Select(p => new SessionRead(p.Key.Source, p.Key.SessionId, p.Group.FolderCount > 1, p.Result.FilesRead))],
                builtAt,
                cancellationToken).ConfigureAwait(false);
            batchWritten = upsert.Result == SnapshotStoreResult.Written;
            held = upsert.Held;
            if (batchWritten)
            {
                Remember(parsed, held, now);
            }
        }

        tracker.Apply(new HeldPassOutcome(batchWritten, discovered, [.. parsed.Select(p => p.Key)], held));
        logger.LogInformation(
            "Usage history pass: {Parsed} sessions parsed, batch {Outcome}, {Held} sessions held",
            parsed.Count,
            batchWritten ? "written" : "refused",
            tracker.Count);
    }

    private void Remember(List<ParsedSession> parsed, IReadOnlyList<HeldSession> held, DateTimeOffset now)
    {
        foreach (var p in parsed)
        {
            var hold = held.FirstOrDefault(h => h.Source == p.Key.Source && h.SessionId == p.Key.SessionId)?.Reason;
            var incomplete = p.Result.FilesRead.Any(f => f.ReadKind == ReadKind.Incomplete)
                || (p.Result.Contributions ?? []).Any(r => r.ReadKind == ReadKind.Incomplete);
            entries[p.Key] = new ParsedEntry(p.Group.Signature, incomplete, hold, !ReparsePolicy.IsInsideWindow(p.LatestWrite, now, SessionActivity.ActiveWindow));
        }
    }

    /// <summary>The readers leave the project hash and salt id empty. The project key is the working folder the transcript records; none gives the empty key.</summary>
    private static IEnumerable<ContributionRecord> Stamp(ParsedSession p, ProjectHasher hasher)
    {
        var projectHash = hasher.Hash(p.Result.Session.Cwd ?? string.Empty);
        return (p.Result.Contributions ?? []).Select(r => r with { ProjectHash = projectHash, SaltId = hasher.SaltId });
    }

    private DateTimeOffset LatestWrite(SessionFileGroup group)
    {
        var latest = DateTimeOffset.MinValue;
        foreach (var file in group.Files)
        {
            try
            {
                var written = new DateTimeOffset(fs.FileInfo.New(file).LastWriteTimeUtc, TimeSpan.Zero);
                if (written > latest)
                {
                    latest = written;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A file that vanished since discovery counts as long written; the parse that follows decides what is left of the session.
            }
        }

        return latest;
    }

    private void DropEpoch()
    {
        epoch = null;
        entries.Clear();
        tracker.Reset();
    }

    private static string KeyText(string source, string sessionId) => $"{source.ToLowerInvariant()}:{sessionId}";

    /// <summary>
    /// The instant of the latest <c>give</c> of <c>agent-names</c> that counts (after the latest withdrawal of <c>usage-history</c>) while
    /// the state is <c>given</c>; null otherwise. An instant and not a flag, so that a withdrawal and a new give between two passes still
    /// change the epoch and the names are written again.
    /// </summary>
    private DateTimeOffset? NamesGivenAt(ConsentRecord record)
    {
        if (!gate.IsGiven(ConsentKinds.AgentNames))
        {
            return null;
        }

        var answers = record.Answers(ConsentKinds.AgentNames);
        if (ConsentRules.WithdrawnAt(record.Answers(ConsentKinds.UsageHistory)) is { } withdrawn)
        {
            answers = [.. answers.Where(a => a.At > withdrawn)];
        }

        return ConsentRules.GivenAt(answers);
    }

    private sealed record Epoch(string SaltId, DateTimeOffset? Watermark, DateTimeOffset? NamesGivenAt);

    private sealed record ParsedSession(SessionKey Key, SessionFileGroup Group, ParseResult Result, DateTimeOffset LatestWrite);
}
