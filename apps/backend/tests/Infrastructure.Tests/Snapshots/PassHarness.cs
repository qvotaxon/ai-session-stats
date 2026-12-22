using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Sessions;
using SessionInsights.Infrastructure.Snapshots;
using SessionInsights.Infrastructure.Tests.Consent;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

internal sealed class SettableClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset now = start;

    public override DateTimeOffset GetUtcNow() => now;

    public void Advance(TimeSpan by) => now += by;

    public void Set(DateTimeOffset value) => now = value;
}

internal sealed record UpsertCall(
    IReadOnlyList<ContributionRecord> Contributions,
    IReadOnlyList<NameRecord> Names,
    IReadOnlyList<SessionRead> Sessions,
    DateTimeOffset BuiltAt);

/// <summary>Forwards to the real store and records what the writer asked of it; a test can refuse a batch or run code at the watermark read.</summary>
internal sealed class RecordingStore(ISnapshotStore inner) : ISnapshotStore
{
    public List<UpsertCall> Upserts { get; } = [];

    /// <summary>What the store answered to each call in <see cref="Upserts"/>, in the same order.</summary>
    public List<SnapshotUpsertResult> Results { get; } = [];

    public int WatermarkReads { get; private set; }

    /// <summary>How many times the lock was taken through this store.</summary>
    public int ExclusiveCalls { get; private set; }

    public Func<SnapshotUpsertResult?>? UpsertOverride { get; set; }

    public Action? OnReadClearedAt { get; set; }

    public ProjectHasher? HasherOverride { get; set; }

    public async Task<SnapshotUpsertResult> UpsertAsync(
        IReadOnlyList<ContributionRecord> contributions, IReadOnlyList<NameRecord> names, IReadOnlyList<SessionRead> sessionsRead, DateTimeOffset builtAt, CancellationToken cancellationToken)
    {
        Upserts.Add(new UpsertCall(contributions, names, sessionsRead, builtAt));
        var result = UpsertOverride?.Invoke() ?? await inner.UpsertAsync(contributions, names, sessionsRead, builtAt, cancellationToken);
        Results.Add(result);
        return result;
    }

    public async Task<ClearedAtRead> ReadClearedAtAsync(CancellationToken cancellationToken)
    {
        WatermarkReads++;
        var read = await inner.ReadClearedAtAsync(cancellationToken);
        OnReadClearedAt?.Invoke();
        return read;
    }

    public Task<ClearMarkerRead> ReadClearMarkerAsync(CancellationToken cancellationToken) => inner.ReadClearMarkerAsync(cancellationToken);

    public async Task<ProjectHasher?> GetProjectHasherAsync(CancellationToken cancellationToken) =>
        HasherOverride ?? await inner.GetProjectHasherAsync(cancellationToken);

    public Task<SnapshotStoreResult> RecoverAsync(CancellationToken cancellationToken) => inner.RecoverAsync(cancellationToken);

    public Task<SnapshotRead> ReadAsync(CancellationToken cancellationToken) => inner.ReadAsync(cancellationToken);

    public Task<GrantSaltResult> CreateSaltForGrantAsync(GrantFacts facts, CancellationToken cancellationToken) => inner.CreateSaltForGrantAsync(facts, cancellationToken);

    public Task<SnapshotStoreResult> ClearAsync(DateTimeOffset clearedAt, CancellationToken cancellationToken) => inner.ClearAsync(clearedAt, cancellationToken);

    public Task<SnapshotStoreResult> RemoveSessionsAsync(IReadOnlyList<SessionKeyRef> sessions, CancellationToken cancellationToken) => inner.RemoveSessionsAsync(sessions, cancellationToken);

    public Task DeleteNamesAsync(CancellationToken cancellationToken) => inner.DeleteNamesAsync(cancellationToken);

    public Task DeleteHistoryAsync(CancellationToken cancellationToken) => inner.DeleteHistoryAsync(cancellationToken);

    public Task RunExclusiveAsync(Action<IExclusiveSteps> body, CancellationToken cancellationToken)
    {
        ExclusiveCalls++;
        return inner.RunExclusiveAsync(body, cancellationToken);
    }

    public Task<T> ReadForExportAsync<T>(Func<SnapshotExportRead, T> alongside, CancellationToken cancellationToken) => inner.ReadForExportAsync(alongside, cancellationToken);
}

/// <summary>The sessions the index says are excluded; empty unless a test adds one.</summary>
internal sealed class FakeExcludedList : IExcludedSessionList
{
    public List<SessionKeyRef> Keys { get; } = [];

    public ValueTask<IReadOnlyList<SessionKeyRef>> GetExcludedAsync(CancellationToken cancellationToken) => new([.. Keys]);
}

/// <summary>A reader whose groups and parse results the test sets; it counts what the writer does with it.</summary>
internal sealed class FakeReader(SessionSource source) : ISessionSourceReader
{
    public SessionSource Source => source;

    public List<SessionFileGroup> Groups { get; } = [];

    public int DiscoverCalls { get; private set; }

    public List<(SessionFileGroup Group, DateTimeOffset Now, ParseOptions Options)> ParseCalls { get; } = [];

    public Func<SessionFileGroup, ParseOptions, ParseResult?>? Parse { get; set; }

    public IReadOnlyList<SessionFileGroup> Discover()
    {
        DiscoverCalls++;
        return [.. Groups];
    }

    Session? ISessionSourceReader.Parse(SessionFileGroup group, DateTimeOffset now) => throw new NotSupportedException("The writer parses with contributions.");

    public ParseResult? ParseWithContributions(SessionFileGroup group, DateTimeOffset now, ParseOptions options)
    {
        ParseCalls.Add((group, now, options));
        return Parse?.Invoke(group, options);
    }
}

/// <summary>The real consent layer and store on a mock file system, a fake reader and index, and the pass under test.</summary>
internal sealed class PassHarness
{
    private static readonly ContributionIdBuilder Ids = new();

    public static readonly DateTimeOffset Start = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    public PassHarness(bool startupFinished = true, Func<ConsentFixture, IConsentGate>? gate = null, Func<ConsentFixture, IConsentGate, ISnapshotStore>? store = null)
    {
        Index.GetAllAsync(Arg.Any<CancellationToken>()).Returns(_ => new ValueTask<IReadOnlyList<Session>>([.. Listed]));
        Claude.Parse = DefaultParseResult;
        var chosenGate = gate?.Invoke(Fx) ?? Fx.Gate;
        Store = new RecordingStore(store?.Invoke(Fx, chosenGate) ?? Fx.Snapshots);
        Pass = new UsageHistoryPass(
            Startup, chosenGate, Store, Fx.Store, Index, Excluded, [Claude, Copilot], Fx.Fs, Tracker, Clock, Logger);
        if (startupFinished)
        {
            Startup.MarkFinished();
        }
    }

    public ConsentFixture Fx { get; } = new();

    public RecordingStore Store { get; }

    public SettableClock Clock { get; } = new(Start);

    public ISessionIndex Index { get; } = Substitute.For<ISessionIndex>();

    public FakeExcludedList Excluded { get; } = new();

    public FakeReader Claude { get; } = new(SessionSource.Claude);

    public FakeReader Copilot { get; } = new(SessionSource.Copilot);

    public ConsentStartupState Startup { get; } = new();

    public HeldSessionTracker Tracker { get; } = new();

    public ListLogger<UsageHistoryPass> Logger { get; } = new();

    public UsageHistoryPass Pass { get; }

    public List<Session> Listed { get; } = [];

    public Task RunAsync() => Pass.RunAsync(CancellationToken.None);

    /// <summary>Lists a Claude session and gives its reader a group for it.</summary>
    public SessionFileGroup AddClaude(string id, string? cwd = "C:/work/app", int folderCount = 1, string signature = "sig1", bool listed = true)
    {
        var group = new SessionFileGroup(id, signature, [$"C:/claude/{id}.jsonl"]) { FolderCount = folderCount };
        Claude.Groups.RemoveAll(g => g.SessionId == id);
        Claude.Groups.Add(group);
        Listed.RemoveAll(s => s.Id == id);
        if (listed)
        {
            Listed.Add(new Session { Id = id, Source = SessionSource.Claude, Cwd = cwd, StartedAt = Start.AddDays(-1) });
        }

        return group;
    }

    public static ContributionRecord Row(string session, ReadKind read = ReadKind.Complete, string file = "main.jsonl", int day = 20, string? model = "m1") => new()
    {
        ContributionId = Ids.ForSlice("claude", session, Ids.FileKey(file), new DateOnly(2026, 12, day), model),
        Source = "claude",
        SessionId = session,
        Day = new DateOnly(2026, 12, day),
        Model = model,
        InputTokens = 10,
        ProjectHash = string.Empty,
        SaltId = string.Empty,
        ReadKind = read,
        SchemaVersion = 1,
        FileKey = Ids.FileKey(file),
    };

    public static FileRead File(string file = "main.jsonl", ReadKind read = ReadKind.Complete) => new(Ids.FileKey(file), read);

    public ParseResult? DefaultParseResult(SessionFileGroup group, ParseOptions options) =>
        new(Listed.FirstOrDefault(s => s.Id == group.SessionId) ?? new Session { Id = group.SessionId, Source = SessionSource.Claude },
            [Row(group.SessionId)],
            options.Names ? [new NameRecord(Row(group.SessionId).ContributionId, NameKinds.Skill, "skill-a", 1)] : null)
        {
            FilesRead = [File()],
        };

    public Task GiveHistoryAsync() => Fx.GiveHistoryAsync();

    public Task GiveBothAsync() => Fx.GiveBothAsync();

    public List<ContributionRecord> StoredRows(string month = "2026-12") => Fx.Rows.Stored(month);
}
