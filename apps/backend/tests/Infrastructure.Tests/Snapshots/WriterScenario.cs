using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SessionInsights.Application.Common;
using NSubstitute;
using SessionInsights.Application.Snapshots;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Sessions;
using SessionInsights.Infrastructure.Snapshots;
using SessionInsights.Infrastructure.Tests.Consent;
using Shouldly;
using static SessionInsights.Infrastructure.Tests.TestSupport;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>A time provider whose local zone a test can change between two passes.</summary>
internal sealed class SwitchableZone : TimeProvider
{
    public TimeZoneInfo Zone { get; set; } = TimeZoneInfo.Utc;

    public override TimeZoneInfo LocalTimeZone => Zone;
}

/// <summary>What one parse of the real Claude reader saw: the message ids in the files at that moment, and the live tool call total.</summary>
internal sealed record ReadSeen(IReadOnlySet<string> MessageIds, long ToolCalls);

/// <summary>Wraps the real Claude reader and notes, for every parse the writer asks for, what the files held at that moment.</summary>
internal sealed partial class RecordingReader(ClaudeSessionReader inner, Func<string, string> readFile) : ISessionSourceReader
{
    public List<ReadSeen> Reads { get; } = [];

    /// <summary>The options of every parse the writer asked for, also of a parse that gave no result.</summary>
    public List<ParseOptions> Options { get; } = [];

    public SessionSource Source => inner.Source;

    public IReadOnlyList<SessionFileGroup> Discover() => inner.Discover();

    public Session? Parse(SessionFileGroup group, DateTimeOffset now) => inner.Parse(group, now);

    public ParseResult? ParseWithContributions(SessionFileGroup group, DateTimeOffset now, ParseOptions options)
    {
        Options.Add(options);
        var result = inner.ParseWithContributions(group, now, options);
        if (result is not null)
        {
            var ids = group.Files.SelectMany(f => MessageId().Matches(readFile(f)).Select(m => m.Groups[1].Value)).ToHashSet(StringComparer.Ordinal);
            Reads.Add(new ReadSeen(ids, result.Session.ToolCallTotal));
        }

        return result;
    }

    [GeneratedRegex("\"message\":\\{\"id\":\"([^\"]+)\"")]
    private static partial Regex MessageId();
}

/// <summary>
/// One Claude session on a mock file system, the real reader, the real consent layer and store, and the writer's pass, run one step at
/// a time. After every step the two invariants of #551 are asserted over all stored slices of the session:
/// (1) the stored assistant turns, main and subagent together, equal the distinct <c>message.id</c> values of the union of all reads the
/// store accepted, and are never more than the union of all reads; (2) the stored tool calls equal the live session's tool call total
/// at the last read the store accepted.
/// </summary>
internal sealed class WriterScenario
{
    private readonly HashSet<string> allIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> writtenIds = new(StringComparer.Ordinal);
    private long? lastWrittenToolCalls;

    public WriterScenario()
    {
        Index.GetAllAsync(Arg.Any<CancellationToken>()).Returns(_ => new ValueTask<IReadOnlyList<Session>>([Listed]));
        Startup.MarkFinished();
        Store = new RecordingStore(Fx.Snapshots);
        Reader = new RecordingReader(
            new ClaudeSessionReader(Fx.Fs, Options(), NullLogger<ClaudeSessionReader>.Instance, Zone, new ContributionIdBuilder()),
            path => Fx.Fs.File.ReadAllText(path));
        Pass = NewPass();
    }

    public string Id { get; } = NewId();

    public ConsentFixture Fx { get; } = new();

    public SettableClock Clock { get; } = new(PassHarness.Start);

    public SwitchableZone Zone { get; } = new();

    public RecordingStore Store { get; }

    public RecordingReader Reader { get; }

    public HeldSessionTracker Tracker { get; private set; } = new();

    public UsageHistoryPass Pass { get; private set; }

    public ListLogger<UsageHistoryPass> Logger { get; private set; } = new();

    public ISessionIndex Index { get; } = Substitute.For<ISessionIndex>();

    public FakeExcludedList Excluded { get; } = new();

    public ConsentStartupState Startup { get; } = new();

    public string MainPath => $@"{ClaudeRoot}\proj\{Id}.jsonl";

    /// <summary>The same session id as a main transcript in another project folder, as when a session is copied or resumed from another working folder.</summary>
    public string CopyPath(string folder) => $@"{ClaudeRoot}\{folder}\{Id}.jsonl";

    public string SubPath(string name) => $@"{ClaudeRoot}\proj\{Id}\subagents\agent-{name}.jsonl";

    private Session Listed => new() { Id = Id, Source = SessionSource.Claude, Cwd = "C:/work/app", StartedAt = PassHarness.Start.AddDays(-1) };

    public Task GiveHistoryAsync() => Fx.GiveHistoryAsync();

    /// <summary>Writes the transcript and stamps it with a last write <paramref name="age"/> before the clock; under five minutes is "still being written".</summary>
    public void Main(TimeSpan age, params string[] lines) => Put(MainPath, age, lines);

    public void Copy(string folder, TimeSpan age, params string[] lines) => Put(CopyPath(folder), age, lines);

    public void Sub(string name, TimeSpan age, params string[] lines) => Put(SubPath(name), age, lines);

    /// <summary>Changes only the last write time, so that the signature differs and the content does not.</summary>
    public void Touch(string path, TimeSpan age) => Fx.Rows.Mock!.File.SetLastWriteTimeUtc(path, (Clock.GetUtcNow() - age).UtcDateTime);

    /// <summary>The CLI deletes a transcript: the file is gone, and so is its place in the group's signature.</summary>
    public void Prune(string path) => Fx.Rows.Mock!.File.Delete(path);

    /// <summary>The process starts again: nothing the writer remembered survives, the store and the files do.</summary>
    public void Restart()
    {
        Tracker = new HeldSessionTracker();
        Pass = NewPass();
    }

    /// <summary>Why the store held the session in the last batch, or null when it wrote it.</summary>
    public HoldReason? LastHold => Store.Results[^1].Held.FirstOrDefault(h => h.SessionId == Id)?.Reason;

    public int ParseCount => Reader.Reads.Count;

    public List<ContributionRecord> Stored() => [.. Fx.Rows.Stored("2026-12").OrderBy(r => r.ContributionId, StringComparer.Ordinal)];

    /// <summary>The stored messages: every assistant row of these scenarios carries the default 5 input tokens of <c>Asst</c>.</summary>
    public long StoredTurns() => Stored().Sum(r => r.InputTokens ?? 0) / 5;

    public long StoredToolCalls() => Stored().Sum(r => r.ToolCalls ?? 0);

    /// <summary>
    /// Runs one pass without asserting the two invariants. After a Clear the invariants cannot hold as written: they count every message id
    /// the files hold, and a Clear deliberately drops the units before the watermark, so the tests of a Clear assert the stored values
    /// themselves.
    /// </summary>
    public Task PassOnlyAsync() => Pass.RunAsync(CancellationToken.None);

    /// <summary>Runs one pass, takes note of what it read and whether the store accepted it, and asserts the two invariants.</summary>
    public async Task StepAsync()
    {
        var parsedBefore = Reader.Reads.Count;
        var resultsBefore = Store.Results.Count;
        await Pass.RunAsync(CancellationToken.None);

        foreach (var read in Reader.Reads.Skip(parsedBefore))
        {
            allIds.UnionWith(read.MessageIds);
        }

        if (Reader.Reads.Count > parsedBefore && Store.Results.Count > resultsBefore)
        {
            var result = Store.Results[^1];
            var accepted = result.Result == SnapshotStoreResult.Written && result.Held.All(h => h.SessionId != Id);
            if (accepted)
            {
                var read = Reader.Reads[^1];
                writtenIds.UnionWith(read.MessageIds);
                lastWrittenToolCalls = read.ToolCalls;
            }
        }

        AssertInvariants();
    }

    private void AssertInvariants()
    {
        StoredTurns().ShouldBe(writtenIds.Count, "stored assistant turns must be the distinct message ids of the reads the store accepted");
        StoredTurns().ShouldBeLessThanOrEqualTo(allIds.Count, "no message may be counted that no read has seen");
        StoredToolCalls().ShouldBe(lastWrittenToolCalls ?? 0, "stored tool calls must be the live total at the last accepted read");
    }

    private void Put(string path, TimeSpan age, string[] lines)
    {
        WriteLines(Fx.Rows.Mock!, path, lines);
        Touch(path, age);
    }

    private UsageHistoryPass NewPass()
    {
        Logger = new ListLogger<UsageHistoryPass>();
        return new(Startup, Fx.Gate, Store, Fx.Store, Index, Excluded, [Reader], Fx.Fs, Tracker, Clock, Logger);
    }
}
