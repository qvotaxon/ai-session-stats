using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;

namespace SessionInsights.Infrastructure.Sessions;

/// <summary>Persisted set of session ids that must never be listed (report forks and the app's own Copilot runs). Stored in excluded-sessions.json.</summary>
internal sealed class ExcludedSessionsStore : IExcludedSessions
{
    private readonly IFileSystem fs;
    private readonly ILogger<ExcludedSessionsStore> logger;
    private readonly string path;
    private readonly HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock gate = new();
    private readonly HashSet<string> waiting = new(StringComparer.OrdinalIgnoreCase); // refused while the list was unreadable
    private bool loaded;
    private string? loggedFailure;

    public ExcludedSessionsStore(IFileSystem fs, IOptions<SessionInsightsOptions> options, ILogger<ExcludedSessionsStore> logger)
    {
        this.fs = fs;
        this.logger = logger;
        path = fs.Path.Combine(options.Value.ResolveDataRoot(), "excluded-sessions.json");
        TryLoad();
    }

    public bool Contains(string sessionId)
    {
        lock (gate)
        {
            // The live list only asks this, so a list that could not be read is tried again here.
            if (!loaded && loggedFailure is not null && TryLoad())
            {
                RecordWaiting();
            }

            return ids.Contains(sessionId) || waiting.Contains(sessionId);
        }
    }

    public IReadOnlyList<string> List()
    {
        lock (gate)
        {
            EnsureLoaded();
            // The waiting ids too, also when writing them failed just now: they must not reach the usage history.
            return [.. ids.Union(waiting, ids.Comparer)];
        }
    }

    public void Add(string sessionId)
    {
        lock (gate)
        {
            try
            {
                EnsureLoaded();
            }
            catch (ExcludedSessionsUnreadableException)
            {
                // A report fork exists already and its caller goes on, so the id is recorded once the list can be read.
                waiting.Add(sessionId);
                throw;
            }

            if (ids.Contains(sessionId))
            {
                return;
            }

            // The file first: an id that is in memory only would never be written again.
            Write(ids.Append(sessionId));
            ids.Add(sessionId);
            loaded = true;
        }
    }

    // A temporary file that is moved over the list, so that an interrupted write leaves the old list whole.
    private void Write(IEnumerable<string> all)
    {
        fs.Directory.CreateDirectory(fs.Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        using (var stream = fs.FileStream.New(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(JsonSerializer.SerializeToUtf8Bytes(all.OrderBy(i => i, StringComparer.Ordinal)));
            stream.Flush(flushToDisk: true);
        }

        fs.File.Move(temp, path, overwrite: true);
    }

    private void EnsureLoaded()
    {
        if (!loaded && !TryLoad())
        {
            throw new ExcludedSessionsUnreadableException();
        }

        RecordWaiting();
    }

    private void RecordWaiting()
    {
        if (waiting.Count == 0)
        {
            return;
        }

        try
        {
            Write(ids.Union(waiting, ids.Comparer));
            ids.UnionWith(waiting);
            waiting.Clear();
            loaded = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Kept for the next use of the list.
            logger.LogWarning("Could not record the waiting session ids ({ExceptionType})", ex.GetType().Name);
        }
    }

    // False when there is a list that cannot be read; it is then left as it is (#743).
    private bool TryLoad()
    {
        try
        {
            var stored = JsonSerializer.Deserialize<string?[]>(fs.File.ReadAllText(path));
            if (stored is null || stored.Contains(null))
            {
                throw new JsonException();
            }

            ids.UnionWith(stored!);
            loaded = true;
            return true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // Not marked as loaded: a list that comes back is read before anything is written. File.Exists would also answer
            // false for a folder that cannot be reached. The unreadable state has ended, so the next one is logged again.
            loggedFailure = null;
            return true;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            var type = ex.GetType().Name;
            if (type != loggedFailure)
            {
                loggedFailure = type;
                // No exception object, for the same reason (ADR-0008).
                logger.LogWarning(
                    "Could not load the excluded sessions file excluded-sessions.json ({ExceptionType}). It is left as it is and usage history waits.",
                    type);
            }

            return false;
        }
    }
}

