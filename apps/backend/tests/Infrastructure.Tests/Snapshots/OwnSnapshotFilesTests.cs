using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Snapshots;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Snapshots.StoreFixture;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>The rule of issue #695 that says whether a file under <c>snapshots/</c> is the app's own: its whole name is on the list, unless its content proves that it is somebody else's.</summary>
public sealed class OwnSnapshotFilesTests
{
    [Theory]
    [InlineData(false, "salt.json")]
    [InlineData(false, "cleared.json")]
    [InlineData(false, "index.json")]
    [InlineData(false, "write-pending.json")]
    [InlineData(false, "replace-pending.json")]
    [InlineData(false, "2026-01.jsonl")]
    [InlineData(false, "2026-12.jsonl")]
    [InlineData(true, "2026-09.jsonl")]
    public void Find_ListedName_AlsoAsTempFileAndInOtherCasing_IsOnTheList(bool inNames, string name)
    {
        foreach (var candidate in new[] { name, name + ".tmp", name.ToUpperInvariant(), name.ToUpperInvariant() + ".TMP" })
        {
            OwnSnapshotFiles.Find(PlaceOf(inNames), candidate).ShouldNotBeNull(candidate);
        }
    }

    [Theory]
    [InlineData(false, "notes.jsonl")]
    [InlineData(false, "x.tmp")]
    [InlineData(false, "other.json")]
    [InlineData(false, "2026-00.jsonl")]
    [InlineData(false, "2026-13.jsonl")]
    [InlineData(false, "2026-1.jsonl")]
    [InlineData(false, "26-12.jsonl")]
    [InlineData(false, "2026-12 - Copy.jsonl")]
    [InlineData(false, "2026-12-PC.jsonl")]
    [InlineData(false, "2026-12.json")]
    [InlineData(false, "2026-12.jsonl.bak")]
    [InlineData(false, "2026-12.jsonl.tmp.tmp")]
    [InlineData(false, "2026-12.jsonl\n")]
    [InlineData(false, "x2026-12.jsonl")]
    [InlineData(false, "٢٠٢٦-١٢.jsonl")]
    [InlineData(false, "index.json.bak")]
    [InlineData(false, "old-salt.json")]
    [InlineData(false, "salt.json ")]
    [InlineData(true, "salt.json")]
    [InlineData(true, "index.json")]
    [InlineData(true, "write-pending.json")]
    [InlineData(true, "notes.jsonl")]
    public void Find_OtherName_IsNotOnTheList(bool inNames, string name) =>
        OwnSnapshotFiles.Find(PlaceOf(inNames), name).ShouldBeNull();

    [Theory]
    [InlineData("2026-12.jsonl", true)]
    [InlineData("2026-01.JSONL", true)]
    [InlineData("2026-12.jsonl.tmp", false)]
    [InlineData("salt.json", false)]
    [InlineData("notes.jsonl", false)]
    public void IsMonthFile_WholeMonthNameOnly_NeverItsTempFile(string name, bool expected) =>
        OwnSnapshotFiles.IsMonthFile(name).ShouldBe(expected);

    public static TheoryData<bool, string, string> OwnContent()
    {
        var data = new TheoryData<bool, string, string>();
        foreach (var (name, field) in FieldsByName())
        {
            var lines = name.EndsWith(".jsonl", StringComparison.Ordinal);
            string[] contents =
            [
                string.Empty, "  \r\n", "{}", "[]", "\0\0\0\0", "row", "x", "{ unreadable", "null", "5", "\"text\"",
                "{\"other\":1} trailing", "{\"other\":1,}", "// a comment\n{\"other\":1}", "{\"\\uD800\":1}",
                $"{{\"{field}\":1}}", $"{{\"{field.ToUpperInvariant()}\":null}}", $"{{\"other\":1,\"{field}\":[]}}",
            ];
            foreach (var content in contents)
            {
                data.Add(false, name, content);
            }

            if (lines)
            {
                data.Add(false, name, "{}\n{}\n");
                data.Add(false, name, "{\"other\":1}\nbroken\n");
                data.Add(false, name, $"{{\"other\":1}}\n{{\"{field}\":\"a\"}}\n");
                data.Add(false, name, "{\"other\":1}\n[1]\n");
                data.Add(false, name, "[{\"other\":1}]\n");
                data.Add(false, name, "{\"other\":1}\n\0\0\0\n");
            }
        }

        data.Add(true, "2026-12.jsonl", "{\"contributionId\":\"a\"}\n");
        return data;
    }

    public static TheoryData<bool, string, string> ForeignContent()
    {
        var data = new TheoryData<bool, string, string>();
        foreach (var (name, _) in FieldsByName())
        {
            data.Add(false, name, "{\"other\":1}");
            data.Add(false, name, "{\"schemaVersion\":1}");
            data.Add(false, name, "{\"nested\":{\"contributionId\":\"a\",\"entries\":{},\"rows\":[]}}");
            if (name.EndsWith(".jsonl", StringComparison.Ordinal))
            {
                data.Add(false, name, "{\"other\":1}\r\n\r\n{\"other\":2}\r\n");
                data.Add(false, name, "{}\n{\"other\":1}\n{}\n");
            }
            else
            {
                data.Add(false, name, "{\n  \"other\": 1\n}\n");
                data.Add(false, name, "[1]");
                data.Add(false, name, "[{\"rows\":1}]");
            }

            // Deeper than the 64 levels that the parser allows by default: still complete and valid.
            data.Add(false, name, "{\"other\":" + new string('[', 200) + new string(']', 200) + "}");
        }

        data.Add(true, "2026-12.jsonl", "{\"other\":1}\n");
        return data;
    }

    [Theory]
    [InlineData("salt.json", 1, "salt.not-from-session-insights.json")]
    [InlineData("salt.json.tmp", 1, "salt.json.not-from-session-insights.tmp")]
    [InlineData("cleared.json", 1, "cleared.not-from-session-insights.json")]
    [InlineData("cleared.json.tmp", 1, "cleared.json.not-from-session-insights.tmp")]
    [InlineData("index.json", 1, "index.not-from-session-insights.json")]
    [InlineData("index.json", 2, "index.not-from-session-insights-2.json")]
    [InlineData("index.json.tmp", 3, "index.json.not-from-session-insights-3.tmp")]
    [InlineData("write-pending.json", 1, "write-pending.not-from-session-insights.json")]
    [InlineData("write-pending.json.tmp", 1, "write-pending.json.not-from-session-insights.tmp")]
    [InlineData("replace-pending.json", 1, "replace-pending.not-from-session-insights.json")]
    [InlineData("replace-pending.json.tmp", 1, "replace-pending.json.not-from-session-insights.tmp")]
    [InlineData("2026-12.jsonl", 1, "2026-12.not-from-session-insights.jsonl")]
    [InlineData("2026-12.jsonl.tmp", 2, "2026-12.jsonl.not-from-session-insights-2.tmp")]
    [InlineData("names", 1, "names.not-from-session-insights")]
    [InlineData("names", 2, "names.not-from-session-insights-2")]
    public void AsideName_IsNeverOnTheList(string name, int attempt, string expected)
    {
        var aside = OwnSnapshotFiles.AsideName(name, attempt);

        aside.ShouldBe(expected);
        OwnSnapshotFiles.Find(OwnSnapshotFiles.Place.Root, aside).ShouldBeNull();
        OwnSnapshotFiles.Find(OwnSnapshotFiles.Place.Names, aside).ShouldBeNull();
    }

    [Theory]
    [MemberData(nameof(OwnContent))]
    public void IsProvablyForeign_EmptyDamagedOrWithOneOfOurFields_IsFalse(bool inNames, string name, string content)
    {
        IsForeign(inNames, name, Encoding.UTF8.GetBytes(content)).ShouldBeFalse();
        IsForeign(inNames, name + ".tmp", Encoding.UTF8.GetBytes(content)).ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(ForeignContent))]
    public void IsProvablyForeign_CompleteJsonWithoutOurFields_IsTrue(bool inNames, string name, string content)
    {
        IsForeign(inNames, name, Encoding.UTF8.GetBytes(content)).ShouldBeTrue();
        IsForeign(inNames, name + ".tmp", Encoding.UTF8.GetBytes(content)).ShouldBeTrue();
    }

    [Fact]
    public void IsProvablyForeign_ByteOrderMarkIsRead_InUtf8AndUtf16()
    {
        foreach (var encoding in new Encoding[] { new UTF8Encoding(true), Encoding.Unicode, Encoding.BigEndianUnicode })
        {
            byte[] bytes = [.. encoding.GetPreamble(), .. encoding.GetBytes("{\"other\":1}")];

            IsForeign(false, "index.json", bytes).ShouldBeTrue(encoding.WebName);
        }
    }

    [Fact]
    public void IsProvablyForeign_ContentThatCannotBeRead_IsFalse()
    {
        foreach (var error in new Exception[] { new IOException("held"), new UnauthorizedAccessException("denied") })
        {
            using var stream = new FailingStream(error);

            OwnSnapshotFiles.Find(OwnSnapshotFiles.Place.Root, "index.json")!.IsProvablyForeign(stream).ShouldBeFalse(error.GetType().Name);
        }
    }

    [Fact]
    public void IsProvablyForeign_LinesFile_StopsAtTheFirstLineThatDecides()
    {
        byte[] bytes = [.. "{\"contributionId\":\"a\"}\n"u8, .. new byte[1_000_000]];
        using var stream = new MemoryStream(bytes);

        OwnSnapshotFiles.Find(OwnSnapshotFiles.Place.Root, "2026-12.jsonl")!.IsProvablyForeign(stream).ShouldBeFalse();

        stream.Position.ShouldBeLessThan(bytes.Length);
    }

    [Fact]
    public async Task EveryFileTheStoreWrote_CutOffOrWithItsTailZeroed_IsOurs()
    {
        Dictionary<(bool InNames, string Name), List<byte[]>> written = [];
        var fx = new StoreFixture();
        // Each file is taken at the move that publishes it, so also the journal, which is gone after a whole write.
        fx.Hooked!.BeforeMove = (source, destination) =>
        {
            if (IsUnderFolder(fx, destination))
            {
                var key = (IsInNames(fx, destination), fx.Fs.Path.GetFileName(destination));
                written.TryAdd(key, []);
                written[key].Add(fx.Fs.File.ReadAllBytes(source));
            }
        };

        await RunEveryKindOfWriteAsync(fx);

        written.Keys.Select(k => k.Name).Distinct().ShouldBe(
            ["salt.json", "cleared.json", "index.json", "write-pending.json", "2026-11.jsonl", "2026-12.jsonl"], ignoreOrder: true);
        written.Keys.ShouldContain(k => k.InNames);
        foreach (var ((inNames, name), versions) in written)
        {
            var kind = OwnSnapshotFiles.Find(PlaceOf(inNames), name).ShouldNotBeNull(name);
            // The first and the last version: every other one has the same shape.
            foreach (var whole in new[] { versions[0], versions[^1] })
            {
                for (var length = 0; length <= whole.Length; length++)
                {
                    using var cut = new MemoryStream(whole[..length]);
                    kind.IsProvablyForeign(cut).ShouldBeFalse($"{name} cut off at {length}");
                    byte[] zeroed = [.. whole[..length], .. new byte[whole.Length - length]];
                    using var tail = new MemoryStream(zeroed);
                    kind.IsProvablyForeign(tail).ShouldBeFalse($"{name} zeroed from {length}");
                }
            }
        }
    }

    [Fact]
    public async Task EveryKindOfWrite_AlsoKilledAtEachMove_LeavesOnlyListedNames()
    {
        var moves = 0;
        for (var killAt = 0; ; killAt++)
        {
            var fx = new StoreFixture();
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
                await RunEveryKindOfWriteAsync(fx);
            }
            catch (IOException)
            {
                killed = true;
            }

            foreach (var file in fx.Fs.Directory.GetFiles(fx.Folder, "*", SearchOption.AllDirectories))
            {
                var parent = fx.Fs.Path.GetDirectoryName(file);
                (parent == fx.Folder || parent == fx.NamesFolder).ShouldBeTrue(file);
                var kind = OwnSnapshotFiles.Find(PlaceOf(IsInNames(fx, file)), fx.Fs.Path.GetFileName(file)).ShouldNotBeNull(file);
                using var content = new MemoryStream(fx.Fs.File.ReadAllBytes(file));
                kind.IsProvablyForeign(content).ShouldBeFalse(file);
            }

            if (!killed)
            {
                moves = seen;
                break;
            }
        }

        moves.ShouldBeGreaterThan(10);
    }

    /// <summary>A grant, rows and name rows, a second write, the removal of a session, a Clear, a new project key and the names deletion.</summary>
    private static async Task RunEveryKindOfWriteAsync(StoreFixture fx)
    {
        fx.Gate.Given.Add(ConsentKinds.AgentNames);
        await fx.GrantAsync();
        var first = fx.Slice("a", Day(11, 20));
        var second = fx.Slice("b", Day(12, 20), session: "s2");
        await fx.UpsertAsync([first, second], [new NameRecord(first.ContributionId, NameKinds.Skill, "review", 2), new NameRecord(second.ContributionId, NameKinds.Skill, "plan", 1)]);
        await fx.UpsertAsync([fx.Slice("a", Day(12, 21), tokens: 99)], []);
        (await fx.Store.RemoveSessionsAsync([new SessionKeyRef("claude", "s2")], CancellationToken.None)).ShouldBe(SnapshotStoreResult.Written);
        (await fx.Store.ClearAsync(Built.AddDays(1), CancellationToken.None)).ShouldBe(SnapshotStoreResult.Written);
        fx.Fs.File.Delete(fx.SaltPath);
        await fx.Store.RunExclusiveAsync(steps => steps.StartNewProjectKey(Built.AddDays(2)), CancellationToken.None);
        await fx.RefreshHasherAsync();
        var third = fx.Slice("c", Day(12, 22));
        await fx.UpsertAsync([third], [new NameRecord(third.ContributionId, NameKinds.Skill, "review", 1)], Built.AddDays(3));
        await fx.Store.DeleteNamesAsync(CancellationToken.None);
    }

    private static bool IsUnderFolder(StoreFixture fx, string path) =>
        path.StartsWith(fx.Folder + fx.Fs.Path.DirectorySeparatorChar, StringComparison.Ordinal);

    private static bool IsInNames(StoreFixture fx, string path) => fx.Fs.Path.GetDirectoryName(path) == fx.NamesFolder;

    private static OwnSnapshotFiles.Place PlaceOf(bool inNames) => inNames ? OwnSnapshotFiles.Place.Names : OwnSnapshotFiles.Place.Root;

    private static bool IsForeign(bool inNames, string name, byte[] content)
    {
        using var stream = new MemoryStream(content);
        return OwnSnapshotFiles.Find(PlaceOf(inNames), name)!.IsProvablyForeign(stream);
    }

    private static IEnumerable<(string Name, string Field)> FieldsByName() =>
    [
        ("salt.json", "saltId"), ("salt.json", "salt"),
        ("cleared.json", "clearedAt"),
        ("index.json", "entries"), ("index.json", "sessions"),
        ("write-pending.json", "rows"), ("write-pending.json", "deleted"), ("write-pending.json", "sessions"),
        ("write-pending.json", "names"), ("write-pending.json", "removedSessions"), ("write-pending.json", "purgedSlices"),
        ("replace-pending.json", "phase"), ("replace-pending.json", "staleIds"),
        ("2026-12.jsonl", "contributionId"),
    ];

    private sealed class FailingStream(Exception error) : MemoryStream([1, 2, 3])
    {
        public override int Read(byte[] buffer, int offset, int count) => throw error;

        public override int Read(Span<byte> buffer) => throw error;
    }
}
