using System.Collections.Generic;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using NSubstitute;
using SessionInsights.Infrastructure.Snapshots;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Common.OwnDataRemovalFixture;

namespace SessionInsights.Infrastructure.Tests.Common;

/// <summary>
/// Issues #597 and #695: the uninstall and a Clear or withdrawal share one list of the store's file names and one rule for content that
/// is provably somebody else's. The uninstall never deletes a file that a Clear keeps.
/// </summary>
public sealed class OwnDataRemovalStoreAgreementTests
{
    private const string Foreign = """{"mine":1}""";

    private static readonly string[] RootNames =
    [
        "salt.json", "cleared.json", "index.json", "write-pending.json", "replace-pending.json",
    ];

    private static readonly string[] NotMonthFiles =
    [
        .. RootNames.Select(n => @"snapshots\" + n),
        .. RootNames.Select(n => @"snapshots\" + n + ".tmp"),
        @"snapshots\2026-11.jsonl.tmp",
        @"snapshots\names\2026-11.jsonl.tmp",
        @"snapshots\REPLACE-PENDING.JSON",
    ];

    // Damaged, cut off, zero bytes and empty documents count as ours; only complete content without a field of ours is somebody else's.
    private static readonly string[] Contents = ["", "x", "{\"mine\":", "\0\0\0", "{}", "[]", "  ", Foreign, "[1]"];

    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        foreach (var name in NotMonthFiles)
        {
            foreach (var content in Contents)
            {
                data.Add(name, content);
            }
        }

        return data;
    }

    /// <summary>A store that is ours by a month file, so that the file under test is decided by itself.</summary>
    private static OwnDataRemovalFixture Store()
    {
        var f = new OwnDataRemovalFixture();
        f.Add(@"snapshots\2026-12.jsonl", ContributionLine);
        return f;
    }

    private static bool OwnForClear(OwnDataRemovalFixture f, string name) => SnapshotFiles.IsOwnFile(
        f.Fs,
        f.At(name),
        name.Contains(@"\names\", System.StringComparison.Ordinal) ? OwnSnapshotFiles.Place.Names : OwnSnapshotFiles.Place.Root,
        checkContent: true);

    [Theory]
    [MemberData(nameof(Cases))]
    public void Run_StoreFileThatIsNoMonthFile_GoesExactlyWhenAClearWouldTakeItForOurs(string name, string content)
    {
        var f = Store();
        f.Add(name, content);
        var ours = OwnForClear(f, name);

        var result = f.Run();

        f.Has(name).ShouldBe(!ours);
        result.Left.ShouldBe(ours ? [] : [name]);
    }

    [Theory]
    [InlineData(@"snapshots\2026-11.jsonl")]
    [InlineData(@"snapshots\names\2026-11.jsonl")]
    public void Run_MonthFile_NeverGoesWhenAClearKeepsIt(string name)
    {
        foreach (var content in Contents.Append(ContributionLine).Append(NameLine))
        {
            var f = Store();
            f.Add(name, content);
            var ours = OwnForClear(f, name);

            f.Run();

            if (!ours)
            {
                f.Has(name).ShouldBeTrue(content);
            }
        }
    }

    [Theory]
    [InlineData(@"snapshots\salt.not-from-session-insights.json", Salt)]
    [InlineData(@"snapshots\index.not-from-session-insights-2.json", "{}")]
    [InlineData(@"snapshots\index.json.not-from-session-insights.tmp", "x")]
    [InlineData(@"snapshots\replace-pending.not-from-session-insights.json", "")]
    [InlineData(@"snapshots\2026-11.not-from-session-insights.jsonl", ContributionLine)]
    [InlineData(@"snapshots\names\2026-11.not-from-session-insights.jsonl", NameLine)]
    [InlineData(@"snapshots\names.not-from-session-insights", "")]
    public void Run_FileTheAppRenamedAside_StaysAndIsNamed(string name, string content)
    {
        var f = Store();
        f.Add(name, content);
        OwnForClear(f, name).ShouldBeFalse();

        var result = f.Run();

        f.Has(name).ShouldBeTrue();
        result.Left.ShouldBe([name]);
    }

    [Fact]
    public void Run_StoreFileAboveTheSizeLimit_StaysAndIsNamed()
    {
        var f = Store();
        f.Add(@"snapshots\index.json", "{}" + new string(' ', 32 * 1024 * 1024));

        var result = f.Run();

        f.Has(@"snapshots\index.json").ShouldBeTrue();
        result.Left.ShouldBe([@"snapshots\index.json"]);
        f.Has(@"snapshots\2026-12.jsonl").ShouldBeFalse();
    }

    [Fact]
    public void Run_StoreFileThatMayNotBeRead_StaysAndIsNamed()
    {
        var f = Store();
        f.Add(@"snapshots\index.json", "{}");
        f.FileSystem = DeniedRead(f.Fs, f.At(@"snapshots\index.json"));

        var result = f.Run();

        f.Has(@"snapshots\index.json").ShouldBeTrue();
        result.Left.ShouldBe([@"snapshots\index.json"]);
        f.Has(@"snapshots\2026-12.jsonl").ShouldBeFalse();
    }

    /// <summary>The salt's name is on the list for <c>snapshots/</c> only, so in <c>names/</c> it is somebody else's whatever it holds.</summary>
    [Fact]
    public void Run_SaltInTheNamesFolder_StaysAndIsNamed()
    {
        var f = Store();
        f.Add(@"snapshots\names\salt.json", Salt);
        OwnForClear(f, @"snapshots\names\salt.json").ShouldBeFalse();

        var result = f.Run();

        f.Has(@"snapshots\names\salt.json").ShouldBeTrue();
        result.Left.ShouldBe([@"snapshots\names\salt.json"]);
        f.Has(@"snapshots\2026-12.jsonl").ShouldBeFalse();
    }

    /// <summary>The mock file system, with one file whose bytes may not be read. It can still be deleted.</summary>
    private static IFileSystem DeniedRead(MockFileSystem inner, string denied)
    {
        var file = Substitute.For<IFile>();
        file.GetAttributes(Arg.Any<string>()).Returns(call => inner.File.GetAttributes(call.Arg<string>()));
        file.Exists(Arg.Any<string>()).Returns(call => inner.File.Exists(call.Arg<string>()));
        file.ReadLines(Arg.Any<string>()).Returns(call => inner.File.ReadLines(call.Arg<string>()));
        file.ReadAllBytes(Arg.Any<string>()).Returns(call => string.Equals(call.Arg<string>(), denied, System.StringComparison.OrdinalIgnoreCase)
            ? throw new System.UnauthorizedAccessException()
            : inner.File.ReadAllBytes(call.Arg<string>()));
        file.When(f => f.Delete(Arg.Any<string>())).Do(call => inner.File.Delete(call.Arg<string>()));
        var directory = Substitute.For<IDirectory>();
        directory.GetFileSystemEntries(Arg.Any<string>()).Returns(call => inner.Directory.GetFileSystemEntries(call.Arg<string>()));
        directory.Exists(Arg.Any<string>()).Returns(call => inner.Directory.Exists(call.Arg<string>()));
        directory.When(d => d.Delete(Arg.Any<string>())).Do(call => inner.Directory.Delete(call.Arg<string>()));
        var fs = Substitute.For<IFileSystem>();
        fs.File.Returns(file);
        fs.Directory.Returns(directory);
        fs.Path.Returns(inner.Path);
        fs.FileInfo.Returns(inner.FileInfo);
        fs.DirectoryInfo.Returns(inner.DirectoryInfo);
        return fs;
    }
}
