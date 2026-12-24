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

    public ExcludedSessionsStore(IFileSystem fs, IOptions<SessionInsightsOptions> options, ILogger<ExcludedSessionsStore> logger)
    {
        this.fs = fs;
        this.logger = logger;
        path = fs.Path.Combine(options.Value.ResolveDataRoot(), "excluded-sessions.json");
        Load();
    }

    public bool Contains(string sessionId)
    {
        lock (gate)
        {
            return ids.Contains(sessionId);
        }
    }

    public IReadOnlyList<string> List()
    {
        lock (gate)
        {
            return [.. ids];
        }
    }

    public void Add(string sessionId)
    {
        lock (gate)
        {
            if (ids.Contains(sessionId))
            {
                return;
            }

            // The file first: an id that is in memory only would never be written again.
            fs.Directory.CreateDirectory(fs.Path.GetDirectoryName(path)!);
            fs.File.WriteAllText(path, JsonSerializer.Serialize(ids.Append(sessionId).OrderBy(i => i, StringComparer.Ordinal)));
            ids.Add(sessionId);
        }
    }

    private void Load()
    {
        try
        {
            if (!fs.File.Exists(path))
            {
                return;
            }

            foreach (var id in JsonSerializer.Deserialize<string[]>(fs.File.ReadAllText(path)) ?? [])
            {
                ids.Add(id);
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            // No exception object: a file exception names the file path, which holds the user name (ADR-0008).
            logger.LogWarning("Could not load the excluded sessions file ({ExceptionType})", ex.GetType().Name);
        }
    }
}

