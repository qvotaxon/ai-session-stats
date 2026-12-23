using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Snapshots;
using SessionInsights.Infrastructure.Tests.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>The readers of the store take only the app's own file names (issue #695), so a file of somebody else's in <c>snapshots/</c> is not read as ours.</summary>
public sealed class UsageHistoryOwnFileNamesTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    [Fact]
    public async Task Export_HoldsNoTextOfOtherNames_AndHoldsTheFileOfTheFirstStoreVersion()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        string[] others = ["notes.jsonl", "x.tmp", "2026-12 - Copy.jsonl", "names/notes.jsonl", "names/x.tmp", "names/salt.json.tmp"];
        foreach (var name in others)
        {
            f.WriteFolder(name, "text of somebody else in " + name);
        }

        f.WriteFolder("replace-pending.json", "{\"phase\":1,\"staleIds\":[\"first-version\"]}");

        var export = await f.NewExport().BuildAsync(Ct);

        export.ToJsonString().ShouldNotContain("somebody else", Case.Sensitive);
        var file = export["otherStoreFiles"]!.AsArray().Single(n => (string)n!["name"]! == "replace-pending.json")!;
        ((string)file["text"]!).ShouldContain("first-version");
    }

    [Fact]
    public async Task Export_NeverHoldsTheSaltTempFile_AlsoInOtherCasing()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        var saltText = f.Fs.File.ReadAllText(f.Rows.SaltPath);
        var salt = (string)JsonNode.Parse(saltText)!["salt"]!;
        f.WriteFolder("SALT.JSON.TMP", saltText);

        var export = await f.NewExport().BuildAsync(Ct);

        // On the decoded names and texts: the JSON of the export escapes characters that a salt can hold, such as '+'.
        foreach (var stored in export["otherStoreFiles"]!.AsArray())
        {
            string.Equals((string)stored!["name"]!, "salt.json.tmp", StringComparison.OrdinalIgnoreCase).ShouldBeFalse("no salt temp file in any casing");
            ((string?)stored["text"] ?? string.Empty).ShouldNotContain(salt, Case.Sensitive);
        }
    }

    [Fact]
    public async Task Export_HoldsNoTextOfSomebodyElsesMonthAndNameFiles()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        f.WriteFolder("2026-12.jsonl", "{\"other\":\"somebody else\"}");
        f.WriteFolder("names/2026-12.jsonl", "{\"other\":\"somebody else\"}");

        var export = await f.NewExport().BuildAsync(Ct);

        export.ToJsonString().ShouldNotContain("somebody else", Case.Sensitive);
    }

    [Fact]
    public async Task FirstGrant_FolderHoldsOnlyOtherNames_CreatesSalt()
    {
        var f = new ConsentFixture();
        f.WriteFolder("notes.jsonl", "mine");
        f.WriteFolder("2026-13.jsonl", "mine");

        SnapshotFiles.HoldsFirstGrantTestFiles(f.Fs, f.Root).ShouldBeFalse();
        await f.GiveHistoryAsync();

        f.Fs.File.Exists(f.Rows.SaltPath).ShouldBeTrue();
        f.Fs.File.ReadAllText(f.Fs.Path.Combine(f.Folder, "notes.jsonl")).ShouldBe("mine");
    }

    [Fact]
    public void Readers_OtherNames_AreNotUsageRowsNorNames()
    {
        var f = new ConsentFixture();
        f.WriteFolder("notes.jsonl", "mine");
        f.WriteFolder("2026-12.jsonl.bak", "mine");
        f.WriteFolder("names/notes.jsonl", "mine");

        SnapshotFiles.HoldsUsageRows(f.Fs, f.Root).ShouldBeFalse();
        SnapshotFiles.HoldsNameRows(f.Fs, f.Root).ShouldBeFalse();
        new UsageHistoryFiles(f.Store, f.Fs, Substitute.For<IFolderFlagsReader>()).Read().NamesHeld.ShouldBeFalse();
    }

    [Fact]
    public async Task Read_CopyWithAnotherName_IsNotCounted_AndOwnNamesInOtherCasingAre()
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        await f.Rows.RefreshHasherAsync();
        var row = f.Rows.Slice("main.jsonl", StoreFixture.Day(12, 1));
        NameRecord[] names = [new NameRecord(row.ContributionId, NameKinds.Skill, "review", 1)];
        (await f.Snapshots.UpsertAsync([row], names, StoreFixture.SessionsOf([row]), StoreFixture.Built, Ct)).Result.ShouldBe(SnapshotStoreResult.Written);
        foreach (var (path, copy) in new[] { (f.Rows.MonthPath("2026-12"), "2026-11 - Copy.jsonl"), (f.Rows.NamesPath("2026-12"), "names/2026-11-PC.jsonl") })
        {
            f.WriteFolder(copy, f.Fs.File.ReadAllText(path).Replace(row.ContributionId, "copied"));
        }

        var read = await f.Snapshots.ReadAsync(Ct);

        read.Health.ShouldBe(SnapshotHealth.Ok);
        read.Rows.Select(r => r.ContributionId).ShouldBe([row.ContributionId]);
        read.Names.Select(n => n.ContributionId).ShouldBe([row.ContributionId]);

        f.Fs.File.Move(f.Rows.MonthPath("2026-12"), f.Fs.Path.Combine(f.Folder, "2026-10.JSONL"));
        SnapshotFiles.HoldsUsageRows(f.Fs, f.Root).ShouldBeTrue();
    }

    [Fact]
    public async Task Read_NoIndexAndOnlyOtherNames_IsNotUnreadable()
    {
        var f = new ConsentFixture();
        f.WriteFolder("notes.jsonl", "mine");

        (await f.Snapshots.ReadAsync(Ct)).Health.ShouldBe(SnapshotHealth.Ok);
    }
}
