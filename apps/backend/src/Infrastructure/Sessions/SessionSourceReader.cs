using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.Linq;
using SessionInsights.Application.Snapshots;
using SessionInsights.Domain.Sessions;

namespace SessionInsights.Infrastructure.Sessions;

/// <summary>The files that make up one session and a signature (path+mtime+size) used as the parse-cache key.</summary>
public sealed record SessionFileGroup(string SessionId, string Signature, IReadOnlyList<string> Files)
{
    /// <summary>The number of project folders that hold this session id (Claude Code); 1 when the source has one folder. The writer (#551) passes it on as <c>ContinuationOnly</c> when it is above 1.</summary>
    public int FolderCount { get; init; } = 1;

    public static string SignatureOf(IFileSystem fs, IEnumerable<string> files) =>
        string.Join('|', files.Select(f =>
        {
            var info = fs.FileInfo.New(f);
            return $"{f};{info.LastWriteTimeUtc.Ticks};{info.Length}";
        }));
}

/// <summary>What <see cref="ISessionSourceReader.ParseWithContributions"/> builds besides the session. Both default to off.</summary>
public sealed record ParseOptions
{
    public static ParseOptions Default { get; } = new();

    public bool Contributions { get; init; }

    public bool Names { get; init; }

    /// <summary>
    /// The Clear watermark (ADR-0008, amendment of #580, "After a Clear"): a counted unit is kept only when every one of its rows
    /// records its own time and the earliest is at or after this instant. Null (the default) keeps every unit. It changes the rows
    /// only, never the <see cref="Domain.Sessions.Session"/>.
    /// </summary>
    public DateTimeOffset? NotBefore { get; init; }
}

/// <summary>
/// The session, and the contribution and name rows when the options asked for them (null when not asked). <see cref="FilesRead"/>
/// lists every transcript file that the read opened, also a file that gave no slice; empty by default, so a reader that does not
/// build contributions needs no change.
/// </summary>
public sealed record ParseResult(Session Session, IReadOnlyList<ContributionRecord>? Contributions, IReadOnlyList<NameRecord>? Names)
{
    public IReadOnlyList<FileRead> FilesRead { get; init; } = [];
}

public interface ISessionSourceReader
{
    SessionSource Source { get; }

    IReadOnlyList<SessionFileGroup> Discover();

    /// <summary>The session only. Runs the same code path as <see cref="ParseWithContributions"/> with the default options.</summary>
    Session? Parse(SessionFileGroup group, DateTimeOffset now);

    /// <summary>Null when the session cannot be read, as <see cref="Parse"/>.</summary>
    ParseResult? ParseWithContributions(SessionFileGroup group, DateTimeOffset now, ParseOptions options);
}

internal sealed class ModelAggregate
{
    private readonly Dictionary<string, (long Requests, TokenUsage Tokens)> values = new(StringComparer.Ordinal);

    public IEnumerable<(string Model, long Requests, TokenUsage Tokens)> Entries => values.Select(v => (v.Key, v.Value.Requests, v.Value.Tokens));

    public void Add(string model, long requests, TokenUsage tokens)
    {
        values.TryGetValue(model, out var cur);
        values[model] = (cur.Requests + requests, (cur.Tokens ?? TokenUsage.Empty).Plus(tokens));
    }

    /// <summary>Keeps the per-field maximum: for cumulative totals that are reported again on every shutdown.</summary>
    public void Max(string model, long requests, TokenUsage tokens)
    {
        values.TryGetValue(model, out var cur);
        values[model] = (Math.Max(cur.Requests, requests), (cur.Tokens ?? TokenUsage.Empty).MaxWith(tokens));
    }

    public void AddAll(ModelAggregate other)
    {
        foreach (var (model, v) in other.values)
        {
            Add(model, v.Requests, v.Tokens);
        }
    }

    public ModelAggregate Minus(ModelAggregate other)
    {
        var result = new ModelAggregate();
        foreach (var (model, v) in values)
        {
            other.values.TryGetValue(model, out var o);
            result.values[model] = (Math.Max(0, v.Requests - o.Requests), v.Tokens.MinusClamped(o.Tokens ?? TokenUsage.Empty));
        }

        return result;
    }

    public ModelAggregate Merge(ModelAggregate other)
    {
        var result = new ModelAggregate();
        result.AddAll(this);
        result.AddAll(other);
        return result;
    }
}

