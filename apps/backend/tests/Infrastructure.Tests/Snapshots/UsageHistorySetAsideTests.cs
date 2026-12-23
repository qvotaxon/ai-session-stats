using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Snapshots;
using SessionInsights.Infrastructure.Tests.Consent;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Consent.ConsentFixture;
using static SessionInsights.Infrastructure.Tests.Snapshots.StoreFixture;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>A write never replaces or deletes a file of somebody else's that has one of the app's names: it is renamed first (issue #695).</summary>
public sealed class UsageHistorySetAsideTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    [Theory]
    [InlineData("give", "salt.json.tmp")]
    [InlineData("give", "salt.json")]
    [InlineData("batch", "index.json")]
    [InlineData("batch", "index.json.tmp")]
    [InlineData("batch", "write-pending.json")]
    [InlineData("batch", "write-pending.json.tmp")]
    [InlineData("batch", "2026-12.jsonl")]
    [InlineData("batch", "2026-12.jsonl.tmp")]
    [InlineData("batch", "names/2026-12.jsonl")]
    [InlineData("batch", "names/2026-12.jsonl.tmp")]
    [InlineData("clear", "cleared.json")]
    [InlineData("clear", "cleared.json.tmp")]
    [InlineData("startup-clear", "cleared.json")]
    [InlineData("startup-clear", "cleared.json.tmp")]
    [InlineData("new-key", "salt.json")]
    [InlineData("new-key", "salt.json.tmp")]
    [InlineData("new-key", "cleared.json")]
    [InlineData("new-key", "cleared.json.tmp")]
    [InlineData("remove-session", "index.json.tmp")]
    [InlineData("remove-session", "write-pending.json.tmp")]
    [InlineData("remove-session", "2026-12.jsonl.tmp")]
    [InlineData("remove-session", "names/2026-12.jsonl.tmp")]
    [InlineData("names-withdrawal", "write-pending.json.tmp")]
    public async Task Write_OverAFileOfSomebodyElse_SetsItAsideFirst(string action, string name)
    {
        var access = new PlantingAccess();
        var f = new ConsentFixture(folderAccess: access);
        const string Theirs = "{\"other\":\"theirs\"}";
        var path = f.Fs.Path.Combine(f.Folder, name);
        void Plant()
        {
            f.WriteFolder(name, Theirs);
            f.Fs.File.SetLastWriteTimeUtc(path, new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc));
        }

        // Where the store's own read would stop or pause before it writes, or where the name must be taken after that read, the file
        // appears between the read and the write: when the access rule is applied, or when another file is moved into place.
        var late = (action, name) switch
        {
            ("give" or "new-key", "salt.json") or ("new-key", "cleared.json") => "access",
            ("batch", "write-pending.json") => "index-move",
            ("batch", "index.json") => "journal-move",
            _ => null,
        };
        var run = await PrepareAsync(f, action);
        if (late == "access")
        {
            access.OnRestrict = Plant;
        }
        else if (late is not null)
        {
            var moved = late == "index-move" ? f.Rows.IndexPath : f.Rows.JournalPath;
            var planted = false;
            f.Rows.Hooked!.BeforeMove = (_, destination) =>
            {
                if (!planted && destination == moved)
                {
                    planted = true;
                    Plant();
                }
            };
        }
        else
        {
            Plant();
        }

        await run();

        var aside = f.Fs.Path.Combine(f.Fs.Path.GetDirectoryName(path)!, OwnSnapshotFiles.AsideName(f.Fs.Path.GetFileName(path), 1));
        f.Fs.File.ReadAllText(aside).ShouldBe(Theirs);
        f.Fs.File.GetLastWriteTimeUtc(aside).ShouldBe(new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc));
        CountOf(f.Rows, Theirs).ShouldBe(1);
        if (f.Fs.File.Exists(path))
        {
            f.Fs.File.ReadAllText(path).ShouldNotBe(Theirs);
        }
    }

    [Fact]
    public async Task AsideNameTaken_NextNumber_AndAFileThatIsNotInTheWayKeepsItsName()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        await f.UpsertAsync(await f.SliceAsync());
        f.WriteFolder("write-pending.json", "{\"other\":1}");
        f.WriteFolder("write-pending.not-from-session-insights.json", "{\"earlier\":1}");
        f.WriteFolder("replace-pending.json", "{\"other\":2}");

        (await f.UpsertAsync(await f.SliceAsync("s2"))).ShouldBe(SnapshotStoreResult.Written);

        Text(f, "write-pending.not-from-session-insights-2.json").ShouldBe("{\"other\":1}");
        Text(f, "write-pending.not-from-session-insights.json").ShouldBe("{\"earlier\":1}");
        Text(f, "replace-pending.json").ShouldBe("{\"other\":2}");
    }

    [Fact]
    public async Task DataRootWithForwardSlashes_TheirFileIsStillSetAside()
    {
        var fx = new StoreFixture(root: TestSupport.DataRoot.Replace('\\', '/'));
        await fx.GrantAsync();
        fx.Fs.File.WriteAllText(fx.IndexPath, "{\"other\":1}");

        (await fx.UpsertAsync(fx.Slice("a", Day(12, 20)))).ShouldBe(SnapshotStoreResult.Written);

        fx.Fs.File.ReadAllText(fx.Fs.Path.Combine(fx.Folder, "index.not-from-session-insights.json")).ShouldBe("{\"other\":1}");
    }

    [Fact]
    public async Task StaleSliceEmptiesANamesMonth_TheFileOfSomebodyElseStays()
    {
        var fx = new StoreFixture();
        fx.Gate.Given.Add(ConsentKinds.AgentNames);
        await fx.GrantAsync();
        var old = fx.Slice("a", Day(12, 20));
        await fx.UpsertAsync([old], [new NameRecord(old.ContributionId, NameKinds.Skill, "review", 1)]);
        fx.Fs.File.WriteAllText(fx.NamesPath("2026-12"), "{\"other\":1}\n");

        // The same file read again in full without the old slice: its name rows go, and the month has none left.
        (await fx.UpsertAsync(fx.Slice("a", Day(11, 20)))).ShouldBe(SnapshotStoreResult.Written);

        fx.Fs.File.ReadAllText(fx.NamesPath("2026-12")).ShouldBe("{\"other\":1}\n");
    }

    [Fact]
    public async Task WriteKilledAtEveryMove_TheirBytesAreThereOnce_AndTheNextWriteFinishes()
    {
        string[] names =
        [
            "index.json", "index.json.tmp", "write-pending.json.tmp", "2026-12.jsonl", "2026-12.jsonl.tmp", "names/2026-12.jsonl",
            "names/2026-12.jsonl.tmp",
        ];
        var moves = 0;
        for (var killAt = 0; ; killAt++)
        {
            var fx = new StoreFixture();
            fx.Gate.Given.Add(ConsentKinds.AgentNames);
            await fx.GrantAsync();
            fx.Fs.Directory.CreateDirectory(fx.NamesFolder);
            foreach (var name in names)
            {
                fx.Fs.File.WriteAllText(fx.Fs.Path.Combine(fx.Folder, name), Theirs(name));
            }

            var row = fx.Slice("a", Day(12, 20));
            NameRecord[] rows = [new NameRecord(row.ContributionId, NameKinds.Skill, "review", 1)];
            var seen = 0;
            fx.Hooked!.BeforeMove = (_, _) =>
            {
                if (seen++ == killAt)
                {
                    throw new IOException("Killed.");
                }
            };

            var killed = false;
            try
            {
                await fx.UpsertAsync([row], rows);
            }
            catch (IOException)
            {
                killed = true;
            }

            foreach (var name in names)
            {
                CountOf(fx, Theirs(name)).ShouldBe(1, $"{name} after a kill at move {killAt}");
            }

            fx.Hooked.BeforeMove = null;
            fx.NewStore();
            (await fx.UpsertAsync([row], rows)).ShouldBe(SnapshotStoreResult.Written, $"the write after a kill at move {killAt}");
            fx.Stored("2026-12").ShouldHaveSingleItem();
            fx.StoredNames("2026-12").ShouldHaveSingleItem();
            foreach (var name in names)
            {
                CountOf(fx, Theirs(name)).ShouldBe(1, $"{name} after the write that followed a kill at move {killAt}");
            }

            if (!killed)
            {
                moves = seen;
                break;
            }
        }

        moves.ShouldBeGreaterThan(8);

        static string Theirs(string name) => "{\"theirs\":\"" + name + "\"}";
    }

    [Fact]
    public async Task EntryOfTheWrongKind_IsSetAside_AndRowsAndNamesAreStored()
    {
        var fx = new StoreFixture();
        fx.Gate.Given.Add(ConsentKinds.AgentNames);
        await fx.GrantAsync();
        fx.Fs.Directory.CreateDirectory(fx.IndexPath);
        fx.Fs.File.WriteAllText(fx.Fs.Path.Combine(fx.IndexPath, "kept.txt"), "mine");
        fx.Fs.File.WriteAllText(fx.NamesFolder, "their names");
        var row = fx.Slice("a", Day(12, 20));

        (await fx.UpsertAsync([row], [new NameRecord(row.ContributionId, NameKinds.Skill, "review", 1)])).ShouldBe(SnapshotStoreResult.Written);

        fx.Stored("2026-12").ShouldHaveSingleItem();
        fx.StoredNames("2026-12").ShouldHaveSingleItem();
        fx.Fs.File.ReadAllText(fx.Fs.Path.Combine(fx.Folder, "index.not-from-session-insights.json", "kept.txt")).ShouldBe("mine");
        fx.Fs.File.ReadAllText(fx.Fs.Path.Combine(fx.Folder, "names.not-from-session-insights")).ShouldBe("their names");
        var messages = fx.Logger.Entries.Select(e => e.Message).ToList();
        messages.Count(m => m.Contains("renamed", StringComparison.Ordinal)).ShouldBe(2);
        messages.ShouldAllBe(m => !m.Contains("index", StringComparison.Ordinal) && !m.Contains(fx.Root, StringComparison.Ordinal));
    }

    private static async Task<Func<Task>> PrepareAsync(ConsentFixture f, string action)
    {
        if (action == "give")
        {
            return f.GiveHistoryAsync;
        }

        await f.GiveBothAsync();
        await f.Rows.RefreshHasherAsync();
        var row = f.Rows.Slice("main.jsonl", Day(12, 1));
        // Every row has a name row, so that a write of rows rewrites the month file and the names file.
        async Task BatchAsync(params ContributionRecord[] rows) =>
            (await f.Snapshots.UpsertAsync(
                rows, [.. rows.Select(r => new NameRecord(r.ContributionId, NameKinds.Skill, "review", 1))], SessionsOf(rows), Built, Ct))
            .Result.ShouldBe(SnapshotStoreResult.Written);

        if (action == "names-withdrawal")
        {
            f.Rows.Hooked!.BeforeMove = (_, destination) =>
            {
                if (destination == f.Rows.NamesPath("2026-12"))
                {
                    throw new IOException("Killed.");
                }
            };
            await Should.ThrowAsync<IOException>(() => BatchAsync(row));
            f.Rows.Hooked.BeforeMove = null;
            return async () => (await f.Service.WithdrawAsync(ConsentKinds.AgentNames, Ct)).ShouldBe(ConsentChangeResult.Done);
        }

        // A second session, so that the removal of the first one leaves rows to write.
        await BatchAsync(row, f.Rows.Slice("other.jsonl", Day(12, 3), session: "s2"));
        switch (action)
        {
            case "batch":
                return () => BatchAsync(row, f.Rows.Slice("main.jsonl", Day(12, 2)));
            case "clear":
                return async () => (await f.NewClear().ClearAsync(Ct)).ShouldBe(ClearResult.Done);
            case "startup-clear":
                return async () =>
                {
                    f.WriteRoot("snapshots.clear-pending", "{\"clearedAt\":\"2026-12-01T10:00:00Z\"}");
                    await f.Service.StartAsync(Ct);
                };
            case "new-key":
                f.Fs.File.Delete(f.Rows.SaltPath);
                f.Fs.File.Delete(f.Fs.Path.Combine(f.Folder, "cleared.json"));
                f.Seed(string.Join(',', Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1))));
                var record = f.Store.Load();
                record.SetClearedAt(Built);
                f.Store.Write(record).ShouldBeTrue();
                return async () => (await f.NewProjectKey().StartNewProjectKeyAsync(Ct)).ShouldBe(NewProjectKeyResult.Created);
            default:
                return async () => (await f.Snapshots.RemoveSessionsAsync([new SessionKeyRef("claude", "s1")], Ct)).ShouldBe(SnapshotStoreResult.Written);
        }
    }

    private static string Text(ConsentFixture f, string name) => f.Fs.File.ReadAllText(f.Fs.Path.Combine(f.Folder, name));

    private static int CountOf(StoreFixture fx, string text) =>
        fx.FilesUnderFolder().Count(name => fx.Fs.File.ReadAllText(fx.Fs.Path.Combine(fx.Folder, name)) == text);

    private sealed class PlantingAccess : ISnapshotFolderAccess
    {
        public Action? OnRestrict { get; set; }

        public bool TryRestrictToCurrentUser(string folder)
        {
            OnRestrict?.Invoke();
            OnRestrict = null;
            return true;
        }
    }
}

/// <summary>Real sharing rules, Windows only, in a new temporary folder.</summary>
[SupportedOSPlatform("windows")]
public sealed class UsageHistorySetAsideDiskTests : IDisposable
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly string root = Directory.CreateTempSubdirectory("si-set-aside-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public async Task TheirFileHeldOpen_TheWriteFailsAndReplacesNothing_AndSucceedsAfterRelease()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Sharing modes are those of Windows.");
        }

        var f = new ConsentFixture(new FileSystem(), root);
        var temp = Path.Combine(f.Folder, "salt.json.tmp");
        f.WriteFolder("salt.json.tmp", "{\"other\":1}");
        using (new FileStream(temp, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await Should.ThrowAsync<IOException>(() => f.Service.GiveAsync(ConsentKinds.UsageHistory, Ct));
        }

        File.ReadAllText(temp).ShouldBe("{\"other\":1}");
        f.Reader.StateOf(ConsentKinds.UsageHistory).ShouldNotBe(ConsentState.Given);
        await f.GiveHistoryAsync();
        File.ReadAllText(Path.Combine(f.Folder, "salt.json.not-from-session-insights.tmp")).ShouldBe("{\"other\":1}");

        await f.UpsertAsync(await f.SliceAsync());
        var journal = Path.Combine(f.Folder, "write-pending.json");
        File.WriteAllText(journal, "{\"other\":2}");
        var second = await f.SliceAsync("s2");
        using (new FileStream(journal, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await Should.ThrowAsync<IOException>(() => f.UpsertAsync(second));
        }

        File.ReadAllText(journal).ShouldBe("{\"other\":2}");
        (await f.UpsertAsync(second)).ShouldBe(SnapshotStoreResult.Written);
        File.ReadAllText(Path.Combine(f.Folder, "write-pending.not-from-session-insights.json")).ShouldBe("{\"other\":2}");
    }
}
