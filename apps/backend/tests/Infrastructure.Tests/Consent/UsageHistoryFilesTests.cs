using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Text;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.UsageHistory;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Infrastructure.Consent;
using NSubstitute;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Consent.ConsentFixture;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>The file facts of the usage history endpoints (#554, D1) over the real consent store on a mock file system.</summary>
public sealed class UsageHistoryFilesTests
{
    private const string AsideA = "consents.unreadable-20261220T101500Z.json";
    private const string AsideB = "consents.unreadable-20261221T090000Z.json";

    private static readonly FolderFlags Flags = new(true, false, true, false) { DataRootNetwork = true, NeedsOwnSessionsConfirmation = true };

    private sealed class FixedFlags(FolderFlags flags) : IFolderFlagsReader
    {
        public FolderFlags Read() => flags;
    }

    private static UsageHistoryFiles FilesOf(ConsentFixture f) => new(f.Store, f.Fs, new FixedFlags(Flags));

    private static void Put(ConsentFixture f, string relative, int bytes) =>
        f.Rows.Mock!.AddFile(f.Fs.Path.Combine(f.Root, relative), new MockFileData(new byte[bytes]));

    [Fact]
    public void Read_AsideFiles_LeafNamesAndBytes()
    {
        var f = new ConsentFixture();
        Put(f, AsideA, 5);
        Put(f, AsideB, 12);
        Put(f, "consents.json", 99);
        f.AsideFiles().Count.ShouldBe(2);

        var facts = FilesOf(f).Read();

        facts.AsideFiles.OrderBy(a => a.Name, System.StringComparer.Ordinal).Select(a => (a.Name, a.Bytes))
            .ShouldBe([(AsideA, 5L), (AsideB, 12L)]);
        facts.AsideFiles.ShouldAllBe(a => !a.Name.Contains('/') && !a.Name.Contains('\\'));
    }

    [Fact]
    public void Read_StoreBytes_SumOfTheAppsOwnFilesOnly()
    {
        var f = new ConsentFixture();
        Put(f, "consents.json", 1000);
        Put(f, "snapshots/salt.json", 10);
        Put(f, "snapshots/cleared.json", 20);
        Put(f, "snapshots/2026-12.jsonl", 100);
        Put(f, "snapshots/names/2026-12.jsonl", 7);
        Put(f, "snapshots/names/deeper/other.bin", 3);

        FilesOf(f).Read().StoreBytes.ShouldBe(137);
    }

    [Fact]
    public void Read_StoreBytes_CountsTheTempFilesOfTheAppsOwnNames()
    {
        var f = new ConsentFixture();
        Put(f, "snapshots/index.json.tmp", 10);
        Put(f, "snapshots/names/2026-12.jsonl.tmp", 7);
        Put(f, "snapshots/other.tmp", 100);

        FilesOf(f).Read().StoreBytes.ShouldBe(17);
    }

    [Fact]
    public void Read_StoreBytes_ReadsSizesNotContents()
    {
        var f = new ConsentFixture();
        f.Rows.Mock!.AddFile(f.Fs.Path.Combine(f.Root, "snapshots/2026-12.jsonl"), new MockFileData(new byte[100]));
        var file = f.Rows.Mock.GetFile(f.Fs.Path.Combine(f.Root, "snapshots/2026-12.jsonl"));
        file.AllowedFileShare = FileShare.None;

        FilesOf(f).Read().StoreBytes.ShouldBe(100);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("snapshots/2026-12.jsonl", false)]
    [InlineData("snapshots/names/2026-12.jsonl", true)]
    [InlineData("snapshots/names/readme.txt", false)]
    public void Read_NamesHeld_WhenANameFileExists(string file, bool expected)
    {
        var f = new ConsentFixture();
        if (file.Length > 0)
        {
            Put(f, file, 4);
        }

        FilesOf(f).Read().NamesHeld.ShouldBe(expected);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("snapshots/salt.json", true)]
    [InlineData("salt.json", false)]
    [InlineData("snapshots/2026-12.jsonl", false)]
    public void Read_SaltExistence(string file, bool expected)
    {
        var f = new ConsentFixture();
        if (file.Length > 0)
        {
            Put(f, file, 4);
        }

        FilesOf(f).Read().SaltExists.ShouldBe(expected);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("empty-folder", true)]
    [InlineData("snapshots/salt.json", true)]
    [InlineData("snapshots-other/salt.json", false)]
    public void Read_SnapshotsFolderExistence(string content, bool expected)
    {
        var f = new ConsentFixture();
        if (content == "empty-folder")
        {
            f.Rows.Mock!.AddDirectory(f.Fs.Path.Combine(f.Root, "snapshots"));
        }
        else if (content.Length > 0)
        {
            Put(f, content, 4);
        }

        FilesOf(f).Read().SnapshotsFolderExists.ShouldBe(expected);
    }

    [Fact]
    public void Read_Answers_RecordMissingOrUnreadableGivesEmptyLists()
    {
        var missing = new ConsentFixture();
        var unreadable = new ConsentFixture();
        unreadable.WriteRoot("consents.json", "{ not json");
        var ok = new ConsentFixture();
        ok.Seed(
            Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1), Answer("withdraw", 1, 2)) + ","
            + Kind(ConsentKinds.AgentNames, Answer("give", 1, 3)));

        var facts = FilesOf(ok).Read();
        facts.UsageHistoryAnswers.Select(a => a.Action).ShouldBe([ConsentAction.Give, ConsentAction.Withdraw]);
        facts.AgentNamesAnswers.Select(a => a.Action).ShouldBe([ConsentAction.Give]);

        foreach (var f in new[] { missing, unreadable })
        {
            var empty = FilesOf(f).Read();
            empty.UsageHistoryAnswers.ShouldBeEmpty();
            empty.AgentNamesAnswers.ShouldBeEmpty();
        }
    }

    [Fact]
    public void Read_DataFolderAndFlags_AreTheEffectiveRootAndTheReadersFlags()
    {
        var f = new ConsentFixture();

        var facts = FilesOf(f).Read();

        facts.DataFolder.ShouldBe(f.Root);
        facts.FolderFlags.ShouldBeSameAs(Flags);
    }

    public static TheoryData<string> WritesNothingRows() => new() { "no-data-root", "unreadable-record", "data-present" };

    [Theory]
    [MemberData(nameof(WritesNothingRows))]
    public void Read_WritesNothing(string row)
    {
        var f = new ConsentFixture();
        if (row == "unreadable-record")
        {
            f.WriteRoot("consents.json", "{ not json");
            Put(f, AsideA, 5);
        }
        else if (row == "data-present")
        {
            f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)));
            Put(f, "snapshots/salt.json", 10);
            Put(f, "snapshots/names/2026-12.jsonl", 7);
        }

        var before = Image(f);
        if (row == "no-data-root")
        {
            f.Fs.Directory.Exists(f.Root).ShouldBeFalse();
        }

        FilesOf(f).Read();

        Image(f).ShouldBe(before);
        if (row == "unreadable-record")
        {
            f.Fs.File.Exists(f.ConsentsPath).ShouldBeTrue();
            f.AsideFiles().Count.ShouldBe(1);
        }

        if (row == "no-data-root")
        {
            f.Fs.Directory.Exists(f.Root).ShouldBeFalse();
        }
    }

    [Fact]
    public void Read_StoreFileVanishesAfterListing_IsSkipped()
    {
        var f = new ConsentFixture();
        Put(f, "snapshots/2026-11.jsonl", 100);
        Put(f, "snapshots/2026-12.jsonl", 50);
        var files = new UsageHistoryFiles(f.Store, VanishingAfterListing(f, "snapshots/2026-12.jsonl"), new FixedFlags(Flags));

        UsageHistoryFileFacts? facts = null;
        Should.NotThrow(() => facts = files.Read());

        facts!.StoreBytes.ShouldBe(100);
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Root, "snapshots/2026-12.jsonl")).ShouldBeFalse();
    }

    [Fact]
    public void Read_AsideFileVanishesAfterListing_IsNotListed()
    {
        var f = new ConsentFixture();
        Put(f, AsideA, 5);
        Put(f, AsideB, 12);
        f.AsideFiles().Count.ShouldBe(2);
        var files = new UsageHistoryFiles(f.Store, VanishingAfterListing(f, AsideB), new FixedFlags(Flags));

        UsageHistoryFileFacts? facts = null;
        Should.NotThrow(() => facts = files.Read());

        facts!.AsideFiles.Select(a => (a.Name, a.Bytes)).ShouldBe([(AsideA, 5L)]);
    }

    /// <summary>
    /// A file system that deletes <paramref name="relative"/> the moment its size is asked for: after the folder was listed and before the
    /// length is read, which is the race of a file that another program removes in between. Deterministic, no timing.
    /// </summary>
    private static System.IO.Abstractions.IFileSystem VanishingAfterListing(ConsentFixture f, string relative)
    {
        var inner = f.Fs;
        var target = inner.Path.GetFullPath(inner.Path.Combine(f.Root, relative));
        var infos = Substitute.For<System.IO.Abstractions.IFileInfoFactory>();
        infos.New(Arg.Any<string>()).Returns(call =>
        {
            var path = call.Arg<string>();
            if (inner.Path.GetFullPath(path) == target)
            {
                inner.File.Delete(path);
            }

            return inner.FileInfo.New(path);
        });
        var fs = Substitute.For<System.IO.Abstractions.IFileSystem>();
        fs.Path.Returns(inner.Path);
        fs.File.Returns(inner.File);
        fs.Directory.Returns(inner.Directory);
        fs.FileInfo.Returns(infos);
        return fs;
    }

    private static List<string> Image(ConsentFixture f)
    {
        var mock = f.Rows.Mock!;
        return
        [
            .. mock.AllDirectories.Select(d => "D " + d),
            .. mock.AllFiles.Select(file => "F " + file + " " + Encoding.UTF8.GetString(mock.GetFile(file).Contents)),
        ];
    }
}
