using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Snapshots;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Consent.ConsentFixture;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>A Clear, a withdrawal, their repeats and the temp-file cleanup delete the app's own files and leave every other file (issue #695).</summary>
public sealed class UsageHistoryOwnFilesOnlyTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private static readonly string[] OwnNames =
    [
        .. WithTemp("salt.json", "cleared.json", "index.json", "write-pending.json", "replace-pending.json", "2026-12.jsonl", "2026-01.JSONL"),
        .. WithTemp("names/2026-12.jsonl"),
    ];

    public static TheoryData<string, bool> PathsWholeAndDamaged()
    {
        var data = new TheoryData<string, bool>();
        foreach (var path in DeletePaths())
        {
            data.Add(path, false);
            data.Add(path, true);
        }

        return data;
    }

    public static TheoryData<string> Paths() => [.. DeletePaths()];

    [Theory]
    [MemberData(nameof(PathsWholeAndDamaged))]
    public async Task DeletePath_EveryOwnName_NoneStaysExceptWhatIsKept(string path, bool damaged)
    {
        var f = await PreparedAsync(path);
        foreach (var name in OwnNames)
        {
            f.WriteFolder(name, damaged ? "x" : WholeTextOf(name));
        }

        await RunAsync(f, path);

        string[] expected = path switch
        {
            "clear" or "startup-pending-clear" => ["cleared.json", "salt.json"],
            "give-after-unfinished" => ["salt.json"],
            "withdraw-names" => [.. OwnNames.Where(n => !n.StartsWith("names/", StringComparison.Ordinal)
                && n != "write-pending.json.tmp" && !(damaged && n == "write-pending.json"))],
            _ => [],
        };
        FilesUnderFolder(f).ShouldBe(expected, ignoreOrder: true);
        if (path is "withdraw-history" or "startup-repeat" or "clear-finishes-withdrawal")
        {
            f.Fs.Directory.Exists(f.Folder).ShouldBeFalse("an empty folder goes");
        }
    }

    [Theory]
    [MemberData(nameof(Paths))]
    public async Task DeletePath_ForeignFiles_StayByteForByte(string path)
    {
        var f = await PreparedAsync(path);
        var clears = path is "clear" or "startup-pending-clear";
        var foreign = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["notes.jsonl"] = "mine",
            ["x.tmp"] = "mine",
            ["2026-12 - Copy.jsonl"] = "{\"contributionId\":\"a\"}",
            ["index.json.bak"] = "mine",
            ["backup/2026-12.jsonl"] = "{\"contributionId\":\"a\"}",
            ["names/notes.txt"] = "mine",
            ["names/deeper/2026-12.jsonl"] = "{\"contributionId\":\"a\"}",
            ["index.json"] = "{\"other\":1}",
            ["replace-pending.json"] = "{\"other\":1}",
            ["write-pending.json"] = "{\"other\":1}",
            ["write-pending.json.tmp"] = "{\"other\":1}",
            ["salt.json"] = "{\"other\":1}",
            ["2026-11.jsonl"] = "{\"other\":1}\n",
            ["names/2026-11.jsonl"] = "{\"other\":1}\n",
            ["cleared.json"] = "{\"other\":2}",
            ["cleared.json.tmp"] = "{\"other\":3}",
            ["salt.json.tmp"] = "{\"other\":4}",
        };
        // A Clear writes the Clear time to cleared.json and a give writes a new salt, each through its temp file, so the other files
        // under those names are renamed first.
        var gives = path == "give-after-unfinished";
        string NameAfter(string name) => (clears && name.StartsWith("cleared.json", StringComparison.Ordinal))
            || (gives && name.StartsWith("salt.json", StringComparison.Ordinal))
            ? OwnSnapshotFiles.AsideName(name, 1)
            : name;

        foreach (var (name, text) in foreign)
        {
            f.WriteFolder(name, text);
        }

        // Some files of ours, so that the deletes run.
        string[] own = ["2026-12.jsonl", "2026-12.jsonl.tmp", "names/2026-12.jsonl"];
        foreach (var name in own)
        {
            f.WriteFolder(name, WholeTextOf(name));
        }

        await RunAsync(f, path);

        string[] expected = path switch
        {
            "withdraw-names" => [.. foreign.Keys, "2026-12.jsonl", "2026-12.jsonl.tmp"],
            "clear" or "startup-pending-clear" => [.. foreign.Keys.Select(NameAfter), "cleared.json"],
            "give-after-unfinished" => [.. foreign.Keys.Select(NameAfter), "salt.json"],
            _ => [.. foreign.Keys],
        };
        FilesUnderFolder(f).ShouldBe(expected, ignoreOrder: true);
        foreach (var (name, text) in foreign)
        {
            f.Fs.File.ReadAllText(f.Fs.Path.Combine(f.Folder, NameAfter(name))).ShouldBe(text, name);
        }

        var messages = f.SnapshotsLogger.Entries.Select(e => e.Message).ToList();
        messages.ShouldContain(m => m.Contains("not written by this app", StringComparison.Ordinal));
        messages.ShouldAllBe(m => !m.Contains("notes", StringComparison.Ordinal) && !m.Contains(f.Root, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Clear_NeverGiven_PurelyForeignFolder_NothingToClearAndNothingWritten()
    {
        var access = Substitute.For<ISnapshotFolderAccess>();
        var f = new ConsentFixture(folderAccess: access);
        f.WriteFolder("notes.jsonl", "mine");
        f.WriteFolder("index.json", "{\"other\":1}");
        f.WriteFolder("names/2026-12.jsonl", "{\"other\":1}");
        var before = f.AllFiles();

        (await f.NewClear().ClearAsync(Ct)).ShouldBe(ClearResult.NothingToClear);

        f.AllFiles().ShouldBe(before);
        access.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task AfterWithdrawal_OnlyUnlistedFilesLeft_NothingOfOursIsSeen()
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        f.WriteFolder("notes.jsonl", "mine");
        f.WriteFolder("backup/2026-12.jsonl", "mine");
        (await f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct)).ShouldBeDoneResult();

        f.Reader.HasStartupWork().ShouldBeFalse();
        (await f.NewClear().ClearAsync(Ct)).ShouldBe(ClearResult.NothingToClear);
        FilesOf(f.Store, f.Fs).Read().SnapshotsFolderExists.ShouldBeFalse();
        f.Fs.File.Exists(f.Rows.LockPath).ShouldBeFalse();
    }

    [Fact]
    public async Task Withdrawal_KilledBeforeTheFolderDelete_NextStartRemovesTheFolder()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        var folder = f.Folder;
        f.Rows.HookedDir!.BeforeDirectoryDelete = path =>
        {
            if (path == folder)
            {
                throw new IOException("Killed.");
            }
        };
        await Should.ThrowAsync<IOException>(() => f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct));
        FilesUnderFolder(f).ShouldBeEmpty();
        f.Rows.HookedDir.BeforeDirectoryDelete = null;

        await f.Service.StartAsync(Ct);

        f.Fs.Directory.Exists(folder).ShouldBeFalse();
    }

    [Fact]
    public async Task Recovery_KeepsOtherTempFilesAndRemovesOurs()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        string[] foreign = ["x.tmp", "names/x.tmp", "names/index.json.tmp", "2026-11.jsonl.tmp"];
        foreach (var name in foreign)
        {
            f.WriteFolder(name, "{\"other\":1}");
        }

        f.WriteFolder("index.json.tmp", "x");
        f.WriteFolder("names/2026-12.jsonl.tmp", "x");

        (await f.Snapshots.RecoverAsync(Ct)).ShouldBe(SnapshotStoreResult.Written);

        FilesUnderFolder(f).ShouldBe([.. foreign, "salt.json"], ignoreOrder: true);
    }

    [Theory]
    [InlineData(ConsentKinds.UsageHistory, "index.json")]
    [InlineData(ConsentKinds.AgentNames, "names/2026-11.jsonl")]
    public async Task Withdrawal_OneOwnFileCannotBeDeleted_EveryOtherOwnFileGoesAndTheNextStartOrGiveFinishes(string kind, string held)
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        string[] own = ["index.json", "2026-12.jsonl", "2026-12.jsonl.tmp", "write-pending.json.tmp", "names/2026-11.jsonl", "names/2026-12.jsonl"];
        foreach (var name in own)
        {
            f.WriteFolder(name, WholeTextOf(name));
        }

        f.WriteFolder("notes.jsonl", "mine");
        f.WriteRoot("snapshots.clear-pending", "{\"clearedAt\":\"2026-12-01T10:00:00Z\"}");
        var heldPath = f.Fs.Path.Combine(f.Folder, held);
        f.Rows.Hooked!.BeforeDelete = path =>
        {
            if (f.Fs.Path.GetFullPath(path) == f.Fs.Path.GetFullPath(heldPath))
            {
                throw new IOException("Held by another program.");
            }
        };

        await Should.ThrowAsync<IOException>(() => f.Service.WithdrawAsync(kind, Ct));

        string[] expected = kind == ConsentKinds.UsageHistory
            ? ["index.json", "notes.jsonl"]
            : ["index.json", "2026-12.jsonl", "2026-12.jsonl.tmp", "notes.jsonl", "salt.json", "names/2026-11.jsonl"];
        FilesUnderFolder(f).ShouldBe(expected, ignoreOrder: true);
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeTrue();
        if (kind == ConsentKinds.UsageHistory)
        {
            f.Fs.File.Exists(f.Rows.LockPath).ShouldBeTrue();
        }

        f.Rows.Hooked.BeforeDelete = null;
        if (kind == ConsentKinds.UsageHistory)
        {
            await f.Service.StartAsync(Ct);
            FilesUnderFolder(f).ShouldBe(["notes.jsonl"]);
        }
        else
        {
            (await f.Service.GiveAsync(ConsentKinds.AgentNames, Ct)).ShouldBeDoneResult();
            f.Fs.Directory.Exists(f.Rows.NamesFolder).ShouldBeFalse();
        }
    }

    [Fact]
    public async Task GiveAfterWithdrawal_UnlistedFileLeft_NewSalt()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        f.WriteFolder("notes.jsonl", "mine");
        (await f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct)).ShouldBeDoneResult();

        await f.GiveHistoryAsync();

        f.Fs.File.Exists(f.Rows.SaltPath).ShouldBeTrue();
    }

    public static TheoryData<string[], bool> ForeignGrantNames()
    {
        string[] names = ["salt.json", "index.json", "cleared.json", "2026-12.jsonl", "write-pending.json"];
        var data = new TheoryData<string[], bool>();
        foreach (var set in names.Select(n => new[] { n }).Append(names))
        {
            data.Add(set, true);
            data.Add(set, false);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ForeignGrantNames))]
    public async Task Give_ForeignFilesUnderGrantNames_SaltRowsStoredAndTheirBytesKept(string[] names, bool afterWithdrawal)
    {
        var f = new ConsentFixture();
        if (afterWithdrawal)
        {
            await f.GiveHistoryAsync();
        }

        foreach (var name in names)
        {
            f.WriteFolder(name, "{\"other\":\"" + name + "\"}");
        }

        if (afterWithdrawal)
        {
            (await f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct)).ShouldBeDoneResult();
        }

        await f.GiveHistoryAsync();

        (await f.UpsertAsync(await f.SliceAsync())).ShouldBe(SnapshotStoreResult.Written);
        var read = await f.Snapshots.ReadAsync(Ct);
        read.Health.ShouldBe(SnapshotHealth.Ok);
        read.Rows.ShouldHaveSingleItem();
        var texts = FilesUnderFolder(f).Select(n => f.Fs.File.ReadAllText(f.Fs.Path.Combine(f.Folder, n))).ToList();
        foreach (var name in names)
        {
            texts.Count(t => t == "{\"other\":\"" + name + "\"}").ShouldBe(1, name);
        }
    }

    [Fact]
    public async Task NamesGiveAfterAnUnfinishedWithdrawal_KeepsAForeignJournal()
    {
        var f = new ConsentFixture();
        f.Seed(string.Join(',',
            Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)),
            Kind(ConsentKinds.AgentNames, Answer("give", 1, 2), Answer("withdraw", 1, 3))));
        f.WriteFolder("write-pending.json", "{\"other\":1}");
        f.WriteFolder("write-pending.json.tmp", "{\"other\":1}");
        f.WriteFolder("names/2026-12.jsonl", WholeTextOf("names/2026-12.jsonl"));

        (await f.Service.GiveAsync(ConsentKinds.AgentNames, Ct)).ShouldBeDoneResult();

        FilesUnderFolder(f).ShouldBe(["write-pending.json", "write-pending.json.tmp"], ignoreOrder: true);
    }

    [Fact]
    public void ChecksWithoutTheStoreLock_OpenNoFileUnderSnapshots()
    {
        var f = new ConsentFixture();
        f.WriteFolder("index.json", "{\"other\":1}");
        f.WriteFolder("names/2026-12.jsonl", "{\"other\":1}");
        List<string> read = [];
        f.Rows.Hooked!.BeforeReadAllText = read.Add;
        f.Rows.Hooked.BeforeReadAllBytes = read.Add;
        f.Rows.Hooked.BeforeReadAllLines = read.Add;
        var streams = Substitute.For<IFileStreamFactory>();
        var fs = Substitute.For<IFileSystem>();
        fs.File.Returns(f.Fs.File);
        fs.Directory.Returns(f.Fs.Directory);
        fs.Path.Returns(f.Fs.Path);
        fs.FileInfo.Returns(f.Fs.FileInfo);
        fs.FileStream.Returns(streams);
        var store = new ConsentStore(fs, Options.Create(new SessionInsightsOptions { DataRoot = f.Root }), f.Files);
        var reader = new ConsentStateReader(store, fs, f.Catalogue);

        reader.HasSnapshotsFolder().ShouldBeTrue("by name only, the answer can only be yes too often");
        reader.HasStartupWork().ShouldBeTrue();
        FilesOf(store, fs).Read().SnapshotsFolderExists.ShouldBeTrue();

        streams.ReceivedCalls().ShouldBeEmpty();
        read.ShouldAllBe(path => !path.StartsWith(f.Folder, StringComparison.Ordinal));
    }

    [Fact]
    public void DataHeld_WithoutTheStoreLock_CountsAMonthFileNameWhateverTheFileHolds()
    {
        var f = new ConsentFixture();
        f.WriteFolder("2026-12.jsonl", "{\"other\":1}");

        f.Reader.DataHeld().ShouldBeTrue("the check runs without the lock, so it opens no file");
    }

    [Fact]
    public async Task DeleteNames_OpensNoFileUnderSnapshotsBeforeItHoldsTheStoreLock()
    {
        var f = new ConsentFixture();
        f.WriteFolder("names/2026-12.jsonl", "{\"other\":1}");
        List<string> opened = [];
        f.Rows.Hooked!.BeforeReadAllText = opened.Add;
        var streams = Substitute.For<IFileStreamFactory>();
        streams.New(Arg.Any<string>(), Arg.Any<FileMode>(), Arg.Any<FileAccess>(), Arg.Any<FileShare>()).Returns(call =>
        {
            opened.Add(call.ArgAt<string>(0));
            return f.Fs.FileStream.New(call.ArgAt<string>(0), call.ArgAt<FileMode>(1), call.ArgAt<FileAccess>(2), call.ArgAt<FileShare>(3));
        });
        var fs = Substitute.For<IFileSystem>();
        fs.File.Returns(f.Fs.File);
        fs.Directory.Returns(f.Fs.Directory);
        fs.Path.Returns(f.Fs.Path);
        fs.FileStream.Returns(streams);
        var options = Options.Create(new SessionInsightsOptions { DataRoot = f.Root });
        var store = new SnapshotStore(fs, options, f.Gate, f.Rows.Access, new ContributionIdBuilder(), f.SnapshotsLogger);

        await store.DeleteNamesAsync(Ct);

        opened.First().ShouldEndWith("snapshots.lock", Case.Sensitive, "the guard before the lock goes by name only");
    }

    private static string[] DeletePaths() =>
        ["clear", "withdraw-history", "withdraw-names", "startup-repeat", "startup-pending-clear", "give-after-unfinished", "clear-finishes-withdrawal"];

    private static IEnumerable<string> WithTemp(params string[] names) => names.SelectMany(n => new[] { n, n + ".tmp" });

    private static string WholeTextOf(string name)
    {
        var plain = name.EndsWith(".tmp", StringComparison.Ordinal) ? name[..^4] : name;
        return plain switch
        {
            "salt.json" => "{\"saltId\":\"a\",\"salt\":\"AAAA\",\"schemaVersion\":1}",
            "cleared.json" => "{\"clearedAt\":\"2026-12-01T10:00:00+00:00\",\"schemaVersion\":1}",
            "index.json" => "{\"schemaVersion\":1,\"entries\":{},\"sessions\":{}}",
            "write-pending.json" => "{\"schemaVersion\":1,\"rows\":[],\"deleted\":[],\"sessions\":{}}",
            "replace-pending.json" => "{\"phase\":\"a\",\"staleIds\":[],\"schemaVersion\":1}",
            _ => "{\"contributionId\":\"a\"}\n",
        };
    }

    /// <summary>The consent record that the path starts from; the folder exists only as far as a give of both kinds made it.</summary>
    private static async Task<ConsentFixture> PreparedAsync(string path)
    {
        var f = new ConsentFixture();
        if (path is "startup-repeat" or "give-after-unfinished" or "clear-finishes-withdrawal")
        {
            f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1), Answer("withdraw", 1, 2)));
        }
        else
        {
            await f.GiveBothAsync();
        }

        return f;
    }

    private static async Task RunAsync(ConsentFixture f, string path)
    {
        switch (path)
        {
            case "clear":
                (await f.NewClear().ClearAsync(Ct)).ShouldBe(ClearResult.Done);
                break;
            case "withdraw-history":
                (await f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct)).ShouldBeDoneResult();
                break;
            case "withdraw-names":
                (await f.Service.WithdrawAsync(ConsentKinds.AgentNames, Ct)).ShouldBeDoneResult();
                break;
            case "startup-repeat":
                await f.Service.StartAsync(Ct);
                break;
            case "startup-pending-clear":
                f.WriteRoot("snapshots.clear-pending", "{\"clearedAt\":\"2026-12-01T10:00:00Z\",\"schemaVersion\":1}");
                await f.Service.StartAsync(Ct);
                f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeFalse();
                break;
            case "give-after-unfinished":
                await f.GiveHistoryAsync();
                break;
            default:
                (await f.NewClear().ClearAsync(Ct)).ShouldBe(ClearResult.Done);
                break;
        }
    }

    private static UsageHistoryFiles FilesOf(ConsentStore store, IFileSystem fs) => new(store, fs, Substitute.For<IFolderFlagsReader>());

    private static List<string> FilesUnderFolder(ConsentFixture f) => [.. f.Rows.FilesUnderFolder().Select(n => n.Replace('\\', '/'))];
}

internal static class OwnFilesResultExtensions
{
    public static void ShouldBeDoneResult(this ConsentChangeResult result) => result.ShouldBe(ConsentChangeResult.Done);
}
