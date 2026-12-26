using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Sessions;
using SessionInsights.Infrastructure.Snapshots;
using SessionInsights.Infrastructure.Tests.Consent;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.ClaudeTranscriptRows;
using static SessionInsights.Infrastructure.Tests.TestSupport;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>
/// The writer and a session that is excluded (#552, ADR-0008): its rows, name rows, slice index entries and file list are removed whether
/// or not the session is held, a session included again is back-filled and not held, and a session that is only held back or unreadable
/// is never removed. The real reader, the real session index, the real consent layer and the real store run on a mock file system.
/// </summary>
public sealed class UsageHistoryExclusionTests
{
    private static readonly TimeSpan Settled = TimeSpan.FromMinutes(30);
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly ContributionIdBuilder Ids = new();

    private static string T(int minute, int hour = 10) => D(20, hour, minute, 12);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Writer_SessionExcluded_IndexEntryRemovedHeldOrNot(bool held)
    {
        var r = new Rig();
        var s = r.S;
        await s.Fx.GiveBothAsync();
        s.Main(Settled, Usr(T(0)), Asst(T(1), "m0", tools: Tools(SkillUse("t1", "skill-a"))));
        if (held)
        {
            s.Sub("1", Settled, Asst(T(2), "m1"));
        }

        var control = NewId();
        r.WriteOther(control, Usr(T(0)), Asst(T(1), "c0", tools: Tools(SkillUse("t9", "skill-control"))));
        await r.PassAsync();
        if (held)
        {
            s.Prune(s.SubPath("1"));
            await r.PassAsync();
            s.LastHold.ShouldBe(HoldReason.FileMissing);
        }

        // Preconditions: the rows, the name row, the slice entries and the file list of the session are there, and the held count says so.
        var before = r.RowsOf(s.Id);
        before.ShouldNotBeEmpty();
        var controlRows = r.RowsOf(control).Count;
        controlRows.ShouldBeGreaterThan(0);
        Names(s).ShouldContain("skill-a");
        Names(s).ShouldContain("skill-control");
        r.IndexText().ShouldContain(Ids.SessionKey("claude", s.Id));
        before.ForEach(row => r.IndexText().ShouldContain(row.ContributionId));
        r.Tracker.Count.ShouldBe(held ? 1 : 0);

        r.ExcludedIds.Add(s.Id);
        await r.PassAsync();

        // Asserted right after the pass that excluded it, before any later pass.
        r.RowsOf(s.Id).ShouldBeEmpty();
        Names(s).ShouldBe(["skill-control"]);
        r.IndexText().ShouldNotContain(Ids.SessionKey("claude", s.Id));
        before.ForEach(row => r.IndexText().ShouldNotContain(row.ContributionId));
        s.Fx.Fs.File.Exists(s.Fx.Rows.JournalPath).ShouldBeFalse();
        r.Tracker.Count.ShouldBe(0);
        r.RowsOf(control).Count.ShouldBe(controlRows, "a session that stays is untouched");
        r.IndexText().ShouldContain(Ids.SessionKey("claude", control));

        await r.PassAsync();
        r.RowsOf(s.Id).ShouldBeEmpty("a later pass does not write the excluded session back");
    }

    [Fact]
    public async Task Writer_SessionReincludedAfterPruning_BackfilledFromPresentFilesNotHeld()
    {
        var r = new Rig();
        var s = r.S;
        await s.GiveHistoryAsync();
        s.Main(Settled, Usr(T(0)), Asst(T(1), "m0"));
        s.Sub("1", Settled, Asst(T(2), "m1"));
        await r.PassAsync();
        s.StoredTurns().ShouldBe(2);

        r.ExcludedIds.Add(s.Id);
        await r.PassAsync();
        s.Stored().ShouldBeEmpty();

        // The CLI prunes the subagent file while the session is excluded; the session is included again.
        s.Prune(s.SubPath("1"));
        r.ExcludedIds.Clear();
        await r.PassAsync();

        s.LastHold.ShouldBeNull("a session included again starts with no file list, so the missing subagent file holds nothing");
        s.StoredTurns().ShouldBe(1, "back-filled from the main file that is present");
        r.Tracker.Count.ShouldBe(0);
    }

    [Fact]
    public async Task Writer_UnparseableSessionNotListed_NotRemoved()
    {
        var r = new Rig();
        var s = r.S;
        await s.GiveHistoryAsync();
        s.Main(Settled, Usr(T(0)), Asst(T(1), "m0"));
        var control = NewId();
        r.WriteOther(control, Usr(T(0)), Asst(T(1), "c0"));
        await r.PassAsync();
        var before = r.RowsOf(s.Id).Select(row => row.ContributionId).Order().ToList();
        before.ShouldNotBeEmpty();
        r.RowsOf(control).Count.ShouldBe(2);

        // A read of the session fails (a sharing violation, say): it is not in the snapshot, so it is not excluded.
        r.Flaky.Unreadable.Add(s.Id);
        s.Touch(s.MainPath, Settled + TimeSpan.FromMinutes(1));
        r.WriteOther(control, Usr(T(0)), Asst(T(1), "c0"), Asst(T(2), "c1"));
        await r.PassAsync();

        (await r.Index.GetAllAsync(Ct)).Select(x => x.Id).ShouldBe([control], "the unreadable session is not listed");
        r.RowsOf(s.Id).Select(row => row.ContributionId).Order().ShouldBe(before);
        r.RowsOf(control).Sum(row => row.InputTokens ?? 0).ShouldBe(10, "control: the pass ran and wrote the other session, both messages");
    }

    [Fact]
    public async Task Writer_HeldBackDuringReportRun_NotRemoved()
    {
        var r = new Rig();
        var s = r.S;
        await s.GiveHistoryAsync();
        s.Main(Settled, Usr(T(0)), Asst(T(1), "m0"));
        var control = NewId();
        r.WriteOther(control, Usr(T(0)), Asst(T(1), "c0"));
        await r.PassAsync();
        var before = r.RowsOf(s.Id).Select(row => row.ContributionId).Order().ToList();
        before.ShouldNotBeEmpty();

        // The files of the session go and come back: the index forgets it, and a session that appears during a report run is held back.
        var lines = new[] { Usr(T(0)), Asst(T(1), "m0") };
        s.Prune(s.MainPath);
        await r.PassAsync();
        r.RowsOf(s.Id).Count.ShouldBe(before.Count);
        r.RunActive = true;
        s.Main(Settled, lines);
        r.WriteOther(control, Usr(T(0)), Asst(T(1), "c0"), Asst(T(2), "c1"));
        await r.PassAsync();

        (await r.Index.GetAllAsync(Ct)).Select(x => x.Id).ShouldBe([control], "the session is held back, not in the snapshot");
        r.RowsOf(s.Id).Select(row => row.ContributionId).Order().ShouldBe(before);
        r.RowsOf(control).Sum(row => row.InputTokens ?? 0).ShouldBe(10, "control: the pass ran and wrote the other session, both messages");
    }

    [Fact]
    public async Task Writer_SessionExcludedBetweenListAndExcludedRead_NotWrittenBack()
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.AddClaude("s1");
        h.AddClaude("s2");
        await h.RunAsync();
        h.StoredRows().Select(row => row.SessionId).Distinct().Order().ShouldBe(["s1", "s2"]);

        // The index refreshed between the two calls: the session list still holds s1, and the excluded list already names it. Both
        // sessions changed, so without the exclusion both would be parsed and written.
        h.AddClaude("s1", signature: "sig2");
        h.AddClaude("s2", signature: "sig2");
        h.Excluded.Keys.Add(new SessionKeyRef("claude", "s1"));
        h.Claude.ParseCalls.Clear();
        await h.RunAsync();

        h.Claude.ParseCalls.Select(c => c.Group.SessionId).ShouldBe(["s2"], "control: the other session is parsed and written");
        h.StoredRows().Select(row => row.SessionId).Distinct().ShouldBe(["s2"]);
    }

    [Fact]
    public async Task Writer_StoredSessionFoundToRunInTheAppsOwnFolder_Removed()
    {
        var r = new Rig();
        var s = r.S;
        await s.GiveHistoryAsync();
        s.Main(Settled, Usr(T(0)), Asst(T(1), "m0"));
        await r.PassAsync();
        s.Stored().ShouldNotBeEmpty();

        var cwd = JsonSerializer.Serialize(SkillAnalysisActivity.WorkingDirectory);
        s.Main(Settled - TimeSpan.FromMinutes(1), $$$"""{"type":"user","timestamp":"{{{T(0)}}}","cwd":{{{cwd}}},"origin":{"kind":"human"},"message":{"content":"x"}}""", Asst(T(1), "m0"));
        await r.PassAsync();

        s.Stored().ShouldBeEmpty();
        (await r.Index.GetAllAsync(Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Writer_ListedSessionWhoseTranscriptIsGone_RemovedAndNoOtherSession()
    {
        var r = new Rig();
        var s = r.S;
        await s.GiveHistoryAsync();
        s.Main(Settled, Usr(T(0)), Asst(T(1), "m0"));
        var control = NewId();
        r.WriteOther(control, Usr(T(0)), Asst(T(1), "c0"));
        await r.PassAsync();
        var before = r.RowsOf(control).Count;
        r.RowsOf(s.Id).ShouldNotBeEmpty();

        s.Prune(s.MainPath);
        r.ExcludedIds.Add(s.Id);
        await r.PassAsync();

        r.RowsOf(s.Id).ShouldBeEmpty();
        r.RowsOf(control).Count.ShouldBe(before);
    }

    [Fact]
    public async Task Writer_ListedIdsAndNothingStored_WritesNoFile()
    {
        var r = new Rig();
        var s = r.S;
        await s.GiveHistoryAsync();
        await r.PassAsync();
        var files = s.Fx.Rows.Mock!;
        var before = files.AllFiles.ToDictionary(f => f, f => files.File.ReadAllText(f));
        r.ExcludedIds.Add(NewId());

        await r.PassAsync();

        files.AllFiles.ToDictionary(f => f, f => files.File.ReadAllText(f)).ShouldBe(before, ignoreOrder: true);
    }

    [Fact]
    public async Task Writer_ExcludedListCannotBeRead_WaitsUntilItCanBeReadAgain()
    {
        var r = new Rig();
        var s = r.S;
        await s.GiveHistoryAsync();
        var fs = s.Fx.Rows.Mock!;
        var list = fs.Path.Combine(Options().Value.ResolveDataRoot(), "excluded-sessions.json");
        fs.AddFile(list, new MockFileData("{"));
        r.ExcludedStore = new ExcludedSessionsStore(s.Fx.Fs, Options(), NullLogger<ExcludedSessionsStore>.Instance);
        r.Restart();
        s.Main(Settled, Usr(T(0)), Asst(T(1), "m0"));
        var control = NewId();
        r.WriteOther(control, Usr(T(0)), Asst(T(1), "c0"));

        await Should.ThrowAsync<IOException>(r.PassAsync);
        s.Stored().ShouldBeEmpty();

        fs.File.WriteAllText(list, JsonSerializer.Serialize(new[] { s.Id }));
        await r.PassAsync();
        r.RowsOf(s.Id).ShouldBeEmpty();
        var stored = r.RowsOf(control).Count;
        stored.ShouldBeGreaterThan(0);

        // Damaged again after a restart: what is stored stays.
        fs.File.WriteAllText(list, "{");
        r.ExcludedStore = new ExcludedSessionsStore(s.Fx.Fs, Options(), NullLogger<ExcludedSessionsStore>.Instance);
        r.Restart();
        await Should.ThrowAsync<IOException>(r.PassAsync);
        r.RowsOf(control).Count.ShouldBe(stored);
    }

    private static string[] Names(WriterScenario s) => [.. s.Fx.Rows.StoredNames("2026-12").Select(n => n.Name).Order()];

    /// <summary>A reader that can fail to read a session, as a sharing violation does; everything else goes to the real reader.</summary>
    private sealed class FlakyReader(ISessionSourceReader inner) : ISessionSourceReader
    {
        public HashSet<string> Unreadable { get; } = [];

        public SessionSource Source => inner.Source;

        public IReadOnlyList<SessionFileGroup> Discover() => inner.Discover();

        public Session? Parse(SessionFileGroup group, DateTimeOffset now) => Unreadable.Contains(group.SessionId) ? null : inner.Parse(group, now);

        public ParseResult? ParseWithContributions(SessionFileGroup group, DateTimeOffset now, ParseOptions options) =>
            Unreadable.Contains(group.SessionId) ? null : inner.ParseWithContributions(group, now, options);
    }

    /// <summary>One scenario's files, consent layer and store, with the real session index (which filters and lists the excluded) feeding the pass.</summary>
    private sealed class Rig
    {
        public Rig()
        {
            S = new WriterScenario();
            Flaky = new FlakyReader(S.Reader);
            Restart();
        }

        public WriterScenario S { get; }

        public FlakyReader Flaky { get; }

        public HashSet<string> ExcludedIds { get; } = new(StringComparer.OrdinalIgnoreCase);

        public bool RunActive { get; set; }

        /// <summary>A real store instead of the substitute over <see cref="ExcludedIds"/>; set it and call <see cref="Restart"/>.</summary>
        public IExcludedSessions? ExcludedStore { get; set; }

        public SessionIndex Index { get; private set; } = null!;

        public HeldSessionTracker Tracker { get; private set; } = null!;

        public UsageHistoryPass Pass { get; private set; } = null!;

        public void Restart()
        {
            var excluded = Substitute.For<IExcludedSessions>();
            excluded.Contains(Arg.Any<string>()).Returns(call => ExcludedIds.Contains(call.Arg<string>()));
            excluded.List().Returns(_ => [.. ExcludedIds]);
            var activity = Substitute.For<IReportActivity>();
            activity.HasActiveRun.Returns(_ => RunActive);
            Index = new SessionIndex([Flaky], ExcludedStore ?? excluded, activity, Substitute.For<ISkillAnalysisActivity>(), Options(), S.Clock, NullLogger<SessionIndex>.Instance);
            Tracker = new HeldSessionTracker();
            Pass = new UsageHistoryPass(
                S.Startup, S.Fx.Gate, S.Store, S.Fx.Store, Index, Index, [Flaky], S.Fx.Fs, Tracker, S.Clock, new ListLogger<UsageHistoryPass>());
        }

        public Task PassAsync() => Pass.RunAsync(Ct);

        /// <summary>Writes another session's main transcript, last written long enough ago to count as finished.</summary>
        public void WriteOther(string id, params string[] lines)
        {
            var path = $@"{ClaudeRoot}\proj\{id}.jsonl";
            WriteLines(S.Fx.Rows.Mock!, path, lines);
            S.Touch(path, Settled);
        }

        public List<ContributionRecord> RowsOf(string id) => [.. S.Stored().Where(row => row.SessionId == id)];

        public string IndexText() => S.Fx.Fs.File.ReadAllText(S.Fx.Rows.IndexPath);
    }
}
