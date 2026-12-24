using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Tests.Snapshots;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.ClaudeTranscriptRows;
using static SessionInsights.Infrastructure.Tests.Consent.UsageHistoryClearFlowTests;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>
/// A Clear that a kill left pending is finished at start (issue #552, step 3, ADR-0008 "The Clear" and "Durable writes, pauses and
/// the start order"). A kill is a hook that throws an exception no code catches, at the chosen point; the test then builds a new
/// <see cref="ConsentFixture"/> over the same files, which has no memory of the first, as a new process has.
/// </summary>
public sealed class UsageHistoryClearStartupTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    /// <summary>The process was killed: not an IO error, so nothing in the code under test can catch it and go on.</summary>
    private sealed class Killed : Exception;

    private static ConsentFixture Restart(ConsentFixture f)
    {
        var g = new ConsentFixture(f.Fs, f.Root, f.Files);
        foreach (var (kind, version) in f.Versions)
        {
            g.Versions[kind] = version;
        }

        return g;
    }

    private static async Task<ConsentStartupState> StartHostedAsync(ConsentFixture g)
    {
        var state = new ConsentStartupState();
        await new ConsentStartup(g.Service, state, new ListLogger<ConsentStartup>()).StartAsync(Ct);
        return state;
    }

    private static void ClearHooks(ConsentFixture f)
    {
        f.Rows.Hooked!.BeforeMove = null;
        f.Rows.Hooked.BeforeDelete = null;
        f.Rows.HookedDir!.BeforeDirectoryDelete = null;
    }

    private static void Kill(ConsentFixture f, string point)
    {
        var fileDeletes = 0;
        var directoryDeleted = false;
        switch (point)
        {
            case "K0":
                f.Rows.Hooked!.BeforeMove = (_, destination) =>
                {
                    if (destination == f.Rows.MarkerPath)
                    {
                        throw new Killed();
                    }
                };
                break;
            case "K1":
                f.Rows.Hooked!.BeforeMove = (_, destination) =>
                {
                    if (destination == f.ConsentsPath)
                    {
                        throw new Killed();
                    }
                };
                break;
            case "K2":
                f.Rows.Hooked!.BeforeMove = (_, destination) =>
                {
                    if (destination == ClearedJsonPath(f))
                    {
                        throw new Killed();
                    }
                };
                break;
            case "K3":
                f.Rows.Hooked!.BeforeDelete = path => KillIf(UnderFolder(f, path));
                f.Rows.HookedDir!.BeforeDirectoryDelete = path => KillIf(UnderFolder(f, path));
                break;
            case "K4":
                f.Rows.Hooked!.BeforeDelete = path => KillIf(UnderFolder(f, path) && ++fileDeletes == 2);
                break;
            case "K4b":
                f.Rows.HookedDir!.BeforeDirectoryDelete = _ => directoryDeleted = true;
                f.Rows.Hooked!.BeforeDelete = _ => KillIf(directoryDeleted);
                break;
            default:
                f.Rows.Hooked!.BeforeDelete = path => KillIf(path == f.Rows.MarkerPath);
                break;
        }
    }

    private static void KillIf(bool now)
    {
        if (now)
        {
            throw new Killed();
        }
    }

    private static async Task<ConsentFixture> StoredWithNamesAsync()
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        await StoreRowAsync(f, withNames: true);
        f.WriteFolder("write-pending.json", "{}");
        f.Rows.FilesUnderFolder().ShouldBe(["2026-12.jsonl", "index.json", "names\\2026-12.jsonl", "salt.json", "write-pending.json"], ignoreOrder: true);
        return f;
    }

    [Theory]
    [InlineData("K1", "given")]
    [InlineData("K2", "given")]
    [InlineData("K3", "given")]
    [InlineData("K4", "given")]
    [InlineData("K4b", "given")]
    [InlineData("K5", "given")]
    [InlineData("K1", "new-text-pending")]
    [InlineData("K3", "new-text-pending")]
    [InlineData("K1", "new-text-declined")]
    [InlineData("K3", "new-text-declined")]
    public async Task Clear_KilledAfterMarker_WatermarksAndDeleteFinishedAtStart(string point, string state)
    {
        var f = await StoredWithNamesAsync();
        var expected = ConsentState.Given;
        if (state != "given")
        {
            f.Versions[ConsentKinds.UsageHistory] = 2;
            expected = ConsentState.NewTextPending;
            if (state == "new-text-declined")
            {
                await f.Service.DeclineAsync(ConsentKinds.UsageHistory, Ct);
                expected = ConsentState.NewTextDeclined;
            }
        }

        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(expected);
        var salt = f.Fs.File.ReadAllText(f.Rows.SaltPath);
        Kill(f, point);

        await Should.ThrowAsync<Killed>(() => f.NewClear(new FixedClock(Reading)).ClearAsync(Ct));
        ClearHooks(f);
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeTrue("the marker is durable before anything else changes");

        var g = Restart(f);
        var startup = await StartHostedAsync(g);

        startup.Finished.ShouldBeTrue();
        g.Rows.FilesUnderFolder().ShouldBe(["cleared.json", "salt.json"]);
        g.Fs.Directory.Exists(g.Rows.NamesFolder).ShouldBeFalse();
        g.Fs.File.Exists(g.Rows.MarkerPath).ShouldBeFalse();
        ClearedAtOfConsents(g).ShouldBe(Ceiled);
        ClearedJson(g).ShouldBe(Ceiled);
        g.Fs.File.ReadAllText(g.Rows.SaltPath).ShouldBe(salt);
        g.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(expected);
    }

    [Fact]
    public async Task Clear_KilledAgainWhileStartFinishesIt_NextStartFinishes()
    {
        var f = await StoredWithNamesAsync();
        Kill(f, "K3");
        await Should.ThrowAsync<Killed>(() => f.NewClear(new FixedClock(Reading)).ClearAsync(Ct));
        ClearHooks(f);

        // The start that finishes the Clear is killed at its first delete.
        Kill(f, "K3");
        await Should.ThrowAsync<Killed>(() => Restart(f).Service.StartAsync(Ct));
        ClearHooks(f);
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeTrue();
        f.Rows.FilesUnderFolder().ShouldContain("2026-12.jsonl");

        var g = Restart(f);
        (await StartHostedAsync(g)).Finished.ShouldBeTrue();

        g.Rows.FilesUnderFolder().ShouldBe(["cleared.json", "salt.json"]);
        g.Fs.File.Exists(g.Rows.MarkerPath).ShouldBeFalse();
        ClearedAtOfConsents(g).ShouldBe(Ceiled);
        ClearedJson(g).ShouldBe(Ceiled);
    }

    [Theory]
    [InlineData("clear")]
    [InlineData("withdrawal")]
    public async Task Clear_KilledBeforeMarkerMove_NothingClearedAtStart_TempRemovedByNextClearOrWithdrawal(string next)
    {
        var f = await StoredWithNamesAsync();
        const string Temp = "snapshots.clear-pending.tmp";
        Kill(f, "K0");

        await Should.ThrowAsync<Killed>(() => f.NewClear(new FixedClock(Reading)).ClearAsync(Ct));
        ClearHooks(f);
        f.AllFiles().ShouldContain(Temp, "the kill left the temp file of the marker");
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeFalse();

        var g = Restart(f);
        (await StartHostedAsync(g)).Finished.ShouldBeTrue();

        g.Rows.Stored("2026-12").Count.ShouldBe(1);
        g.Rows.StoredNames("2026-12").Count.ShouldBe(1);
        g.Fs.File.Exists(g.Rows.IndexPath).ShouldBeTrue();
        ClearedAtOfConsents(g).ShouldBeNull();
        g.Fs.File.Exists(ClearedJsonPath(g)).ShouldBeFalse();
        g.AllFiles().ShouldContain(Temp);

        if (next == "clear")
        {
            (await g.NewClear(new FixedClock(Reading)).ClearAsync(Ct)).ShouldBe(ClearResult.Done);
            g.Rows.Stored("2026-12").ShouldBeEmpty();
        }
        else
        {
            await g.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct);
            g.AllFiles().ShouldBe(["consents.json"]);
        }

        g.AllFiles().ShouldNotContain(Temp);
    }

    [Fact]
    public async Task Clear_KilledBetweenWatermarkAndDelete_NoPreClearRowSurvives()
    {
        var s = new WriterScenario();
        var f = s.Fx;
        await s.GiveHistoryAsync();

        // One unit an hour before the Clear and one an hour after it; both are stored by the first pass, which runs after the Clear's time.
        s.Clock.Set(Ceiled.AddHours(2));
        s.Main(TimeSpan.FromMinutes(30), Usr(D(22, 9, 0, 12)), Asst(D(22, 9, 0, 12), "m1"), Usr(D(22, 11, 0, 12)), Asst(D(22, 11, 0, 12), "m2"));
        await s.PassOnlyAsync();
        s.StoredTurns().ShouldBe(2);

        Kill(f, "K3");
        await Should.ThrowAsync<Killed>(() => f.NewClear(new FixedClock(Reading)).ClearAsync(Ct));
        ClearHooks(f);
        s.StoredTurns().ShouldBe(2, "the kill came before the first delete");
        ClearedJson(f).ShouldBe(Ceiled);

        (await StartHostedAsync(Restart(f))).Finished.ShouldBeTrue();
        s.Stored().ShouldBeEmpty();

        await s.PassOnlyAsync();

        s.StoredTurns().ShouldBe(1, "only the unit after the Clear is written again; the one before it is gone for good");
        s.Stored().ShouldContain(r => r.Model == null, "the user turn after the Clear has its row");
    }

    [Fact]
    public async Task Startup_ClearMarkerWithJournal_JournalDeletedNotRolledForward()
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        await StoreRowAsync(f);
        var second = await f.SliceAsync("s2");
        f.Rows.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination.EndsWith(".jsonl", StringComparison.Ordinal))
            {
                throw new IOException("The process was killed before a month file was written.");
            }
        };
        await Should.ThrowAsync<IOException>(() => f.UpsertAsync(second));
        f.Fs.File.Exists(f.Rows.JournalPath).ShouldBeTrue("the killed write left its journal");
        await f.Snapshots.RunExclusiveAsync(steps => steps.WriteClearMarker(Ceiled), Ct);

        var rolledForward = false;
        f.Rows.Hooked.BeforeMove = (_, destination) => rolledForward |= destination.EndsWith(".jsonl", StringComparison.Ordinal);
        (await StartHostedAsync(Restart(f))).Finished.ShouldBeTrue();

        rolledForward.ShouldBeFalse("a journal is deleted by the Clear, never rolled forward");
        f.Fs.File.Exists(f.Rows.JournalPath).ShouldBeFalse();
        f.Rows.Stored("2026-12").ShouldBeEmpty();
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeFalse();
    }

    [Fact]
    public async Task Startup_Order_ClearBetweenWithdrawalAndRecovery()
    {
        // A pending Clear, a journal that recovery would roll forward and an index with an orphan entry that recovery would clean up.
        var f = await StoredWithNamesAsync();
        f.WriteFolder("write-pending.json", "{\"schemaVersion\":1,\"rows\":[],\"deleted\":[],\"sessions\":{\"k\":[\"g\"]}}");
        await f.Snapshots.RunExclusiveAsync(steps => steps.WriteClearMarker(Ceiled), Ct);
        var events = new List<string>();
        f.Rows.Hooked!.BeforeMove = (_, destination) => events.Add("move:" + f.Fs.Path.GetFileName(destination));
        f.Rows.Hooked.BeforeDelete = path => events.Add("delete:" + f.Fs.Path.GetFileName(path));

        (await StartHostedAsync(Restart(f))).Finished.ShouldBeTrue();

        // The Clear's own steps, in their order: the record, cleared.json, the deletes, the marker last. Recovery writes nothing after them.
        events.Where(e => e.StartsWith("move:", StringComparison.Ordinal) && e != "move:snapshots.clear-pending").ShouldBe(["move:consents.json", "move:cleared.json"]);
        events.IndexOf("move:cleared.json").ShouldBeLessThan(events.IndexOf("delete:write-pending.json"));
        events[^1].ShouldBe("delete:snapshots.clear-pending");
        events.ShouldNotContain("move:index.json");
        f.Rows.FilesUnderFolder().ShouldBe(["cleared.json", "salt.json"]);
    }

    [Fact]
    public async Task Startup_ClearMarkerAndRecordedWithdrawal_WithdrawalWins()
    {
        var f = await StoredWithNamesAsync();
        await f.Snapshots.RunExclusiveAsync(steps => steps.WriteClearMarker(Ceiled), Ct);
        var failed = false;
        f.Rows.HookedDir!.BeforeDirectoryDelete = _ =>
        {
            if (!failed)
            {
                failed = true;
                throw new IOException("The folder is held by another process.");
            }
        };
        await Should.ThrowAsync<IOException>(() => f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct));
        ClearHooks(f);
        f.Fs.Directory.Exists(f.Folder).ShouldBeTrue("the withdrawal's delete failed");
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeTrue();
        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.Withdrawn);

        var g = Restart(f);
        (await StartHostedAsync(g)).Finished.ShouldBeTrue();

        g.AllFiles().ShouldBe(["consents.json"]);
        ClearedAtOfConsents(g).ShouldBeNull();
        g.Fs.File.Exists(ClearedJsonPath(g)).ShouldBeFalse();
    }

    [Fact]
    public async Task Startup_ClearMarkerUnreadable_ClearedAtStartInstant()
    {
        var s = new WriterScenario();
        var f = s.Fx;
        await s.GiveHistoryAsync();

        // m1 is between the older readable copies of the watermark and the start; m2 is after the start.
        s.Main(TimeSpan.FromMinutes(30), Usr(D(20, 12, 0, 12)), Asst(D(20, 12, 0, 12), "m1"), Usr(D(21, 8, 0, 12)), Asst(D(21, 8, 0, 12), "m2"));
        await s.PassOnlyAsync();
        s.StoredTurns().ShouldBe(2);
        var older = new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);
        var record = f.Store.Load();
        record.SetClearedAt(older);
        f.Store.Write(record).ShouldBeTrue();
        f.WriteFolder("cleared.json", "{\"clearedAt\":\"" + older.ToString("o", System.Globalization.CultureInfo.InvariantCulture) + "\",\"schemaVersion\":1}");
        f.WriteRoot("snapshots.clear-pending", "not json");

        var reading = new DateTimeOffset(2026, 12, 21, 6, 0, 0, TimeSpan.Zero).AddTicks(1234);
        var startInstant = new DateTimeOffset(2026, 12, 21, 6, 0, 0, 1, TimeSpan.Zero);
        var g = Restart(f);
        var service = new ConsentService(g.Store, g.Reader, g.Snapshots, g.Catalogue, new FixedClock(reading));
        await service.StartAsync(Ct);

        ClearedAtOfConsents(g).ShouldBe(startInstant);
        ClearedJson(g).ShouldBe(startInstant);
        g.Fs.File.Exists(g.Rows.MarkerPath).ShouldBeFalse();
        s.Stored().ShouldBeEmpty();

        await s.PassOnlyAsync();

        s.StoredTurns().ShouldBe(1, "m1 was written between the older copy and the start, and is not written back; m2 is");
    }

    [Fact]
    public async Task Startup_ClearFinishFails_StateNotFinished_WriterNoPass()
    {
        var h = new PassHarness(startupFinished: false);
        var f = h.Fx;
        await f.GiveHistoryAsync();
        h.AddClaude("s1");
        f.WriteFolder("2026-12.jsonl", "row");
        await f.Snapshots.RunExclusiveAsync(steps => steps.WriteClearMarker(Ceiled.AddDays(-3)), Ct);
        f.Rows.Hooked!.BeforeDelete = path =>
        {
            if (UnderFolder(f, path))
            {
                throw new IOException("The file is held by another process.");
            }
        };

        var failedStart = new ConsentStartupState();
        await new ConsentStartup(f.Service, failedStart, new ListLogger<ConsentStartup>()).StartAsync(Ct);
        await h.RunAsync();

        failedStart.Finished.ShouldBeFalse();
        h.Claude.DiscoverCalls.ShouldBe(0);
        h.Store.Upserts.ShouldBeEmpty();
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeTrue("the Clear is finished by the next start");

        // The control: once the delete works, the next start finishes the Clear and the writer runs.
        f.Rows.Hooked.BeforeDelete = null;
        await new ConsentStartup(f.Service, h.Startup, new ListLogger<ConsentStartup>()).StartAsync(Ct);
        h.Startup.Finished.ShouldBeTrue();
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeFalse();
        await h.RunAsync();

        h.Claude.DiscoverCalls.ShouldBe(1);
        h.StoredRows().Select(r => r.SessionId).ShouldBe(["s1"]);
    }

    [Fact]
    public async Task Startup_ClearMarkerWithNoDurableCopy_MarkerKeptStartFinishes()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        f.Fs.Directory.Delete(f.Folder, recursive: true);
        await f.Snapshots.RunExclusiveAsync(steps => steps.WriteClearMarker(Ceiled), Ct);
        f.Files.Succeeds = false;
        var consentsBefore = f.ReadConsents();

        var state = await StartHostedAsync(Restart(f));

        state.Finished.ShouldBeTrue("the start did not fail: it kept the marker");
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeTrue("no copy of the watermark could be written, so the Clear is not finished");
        f.ReadConsents().ShouldBe(consentsBefore);
        f.AllFiles().ShouldNotContain(file => file.EndsWith("cleared.json", StringComparison.Ordinal));

        f.Files.Succeeds = true;
        var g = Restart(f);
        (await StartHostedAsync(g)).Finished.ShouldBeTrue();

        ClearedAtOfConsents(g).ShouldBe(Ceiled);
        g.Fs.File.Exists(g.Rows.MarkerPath).ShouldBeFalse();
    }

    [Fact]
    public async Task Clear_RuntimeDeleteFails_WriterRefusedUntilRetry()
    {
        var h = new PassHarness();
        var f = h.Fx;
        await f.GiveHistoryAsync();
        h.Clock.Set(Ceiled.AddHours(2));
        h.AddClaude("s1");
        await h.RunAsync();
        h.StoredRows().Select(r => r.SessionId).ShouldBe(["s1"]);

        var failedOnce = false;
        f.Rows.Hooked!.BeforeDelete = path =>
        {
            if (!failedOnce && UnderFolder(f, path))
            {
                failedOnce = true;
                throw new IOException("The file is held by another process.");
            }
        };
        (await f.NewClear(new FixedClock(Reading)).ClearAsync(Ct)).ShouldBe(ClearResult.Failed);
        f.Rows.Hooked.BeforeDelete = null;
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeTrue();

        // The pass finds the Clear pending: it writes nothing, not even the new session, next to rows the Clear has not deleted yet.
        h.AddClaude("s2");
        await h.RunAsync();
        h.Store.Results[^1].Result.ShouldBe(SnapshotStoreResult.ClearPending);
        h.StoredRows().Select(r => r.SessionId).ShouldBe(["s1"]);

        (await f.NewClear(new FixedClock(Reading.AddMinutes(1))).ClearAsync(Ct)).ShouldBe(ClearResult.Done);
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeFalse();
        h.StoredRows().ShouldBeEmpty();

        await h.RunAsync();

        h.StoredRows().Select(r => r.SessionId).Order().ShouldBe(["s1", "s2"]);
    }
}
