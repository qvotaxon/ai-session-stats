using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Data.Sqlite;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Infrastructure.Insights;
using SessionInsights.Infrastructure.Tests.Common;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

/// <summary>
/// The uninstall removal over the insights database, its copies and the notice record (issue #628). On a real disk, Windows only, and
/// only inside a new folder under the temp folder.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class OwnDataRemovalDatabaseTests : IDisposable
{
    private const string Copy = "insights.corrupt-20261229T101500Z.db";
    private const string SecondCopy = "insights.corrupt-20261229T101500Z-1.db";
    private const string Json = "{\"recipe\":\"soup\"}";

    private static readonly string[] Sides = ["-wal", "-shm", "-journal"];

    private readonly string temp = Path.Combine(Path.GetTempPath(), "si-removal-db-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> junctions = [];

    public OwnDataRemovalDatabaseTests()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Junctions and file sharing are Windows behaviour.");
        Directory.CreateDirectory(Folder);
    }

    private string Root => Path.Combine(temp, "data");

    private string Folder => Path.Combine(Root, "insights");

    private string Outside => Path.Combine(temp, "outside");

    public void Dispose()
    {
        // The junctions first, each as itself: nothing is ever deleted through one.
        foreach (var junction in junctions.Where(Directory.Exists))
        {
            Directory.Delete(junction);
        }

        if (Directory.Exists(temp))
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    private OwnDataRemovalResult Run(Action<TimeSpan>? wait = null)
    {
        var fs = new FileSystem();
        return new OwnDataRemoval(
            fs, new SessionInsightsOptions { DataRoot = Root }, Path.Combine(temp, "default"), new EntryLinks(fs), wait ?? (_ => { })).Run();
    }

    private void Write(string name, string content = "x") => File.WriteAllText(Path.Combine(Folder, name), content);

    private void WriteSides(string name)
    {
        foreach (var side in Sides)
        {
            Write(name + side);
        }
    }

    private static void Database(string path, int? mark)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = (mark is null ? string.Empty : $"PRAGMA application_id={mark};")
            + "CREATE TABLE t (x TEXT); INSERT INTO t VALUES ('x')";
        command.ExecuteNonQuery();
    }

    private void OurDatabase(string name) => Database(Path.Combine(Folder, name), OwnInsightsFiles.DatabaseApplicationId);

    private void ForeignDatabase(string name) => Database(Path.Combine(Folder, name), mark: null);

    private static string Notices(
        string id = "1", string noticeEvent = "renamed", string file = Copy, string recordedAt = "2026-12-29T10:15:00.0000000Z") =>
        $$"""{"schemaVersion":1,"insightsNotices":[{"id":"{{id}}","event":"{{noticeEvent}}","file":"{{file}}","recordedAt":"{{recordedAt}}"}]}""";

    /// <summary>Every file with its bytes, as text so that two snapshots compare by content.</summary>
    private static string[] Snapshot(string folder) =>
    [
        .. Directory.GetFiles(folder).Order(StringComparer.Ordinal)
            .Select(path => Path.GetFileName(path) + ":" + Convert.ToBase64String(File.ReadAllBytes(path))),
    ];

    private void ShouldHaveStayed(OwnDataRemovalResult result, params string[] names)
    {
        Directory.GetFileSystemEntries(Folder).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal)
            .ShouldBe(names.Order(StringComparer.Ordinal));
        result.Left.Order(StringComparer.Ordinal).ShouldBe(names.Select(name => @"insights\" + name).Order(StringComparer.Ordinal));
        result.Outcome.ShouldBe(OwnDataRemovalOutcome.Incomplete);
    }

    private void ShouldAllBeGone(OwnDataRemovalResult result)
    {
        result.Left.ShouldBeEmpty();
        result.Outcome.ShouldBe(OwnDataRemovalOutcome.Removed);
        Directory.Exists(Folder).ShouldBeFalse();
    }

    [Fact]
    public void Run_OurDatabaseAloneProvesTheFolder()
    {
        OurDatabase("insights.db");
        WriteSides("insights.db");
        Write(Copy, "damaged");

        ShouldAllBeGone(Run());
    }

    [Theory]
    [InlineData("renamed", Copy)]
    [InlineData("deleted", SecondCopy)]
    [InlineData("newer-noticed", "insights.db")]
    [InlineData("unreadable-noticed", "insights.db")]
    public void Run_ANoticeAloneProvesTheFolder(string noticeEvent, string file)
    {
        Write("notices.json", Notices(noticeEvent: noticeEvent, file: file));
        Write("notices.json.tmp", "{\"insightsNot");
        Write(Copy, "damaged");
        WriteSides(Copy);

        ShouldAllBeGone(Run());
    }

    [Theory]
    [InlineData("{\"notices\":[]}")]
    [InlineData("{\"insightsNotices\":[]}")]
    [InlineData("{\"insightsNotices\":[\"renamed\"]}")]
    [InlineData("{\"insightsNotices\":{}}")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("damaged")]
    [InlineData("""{"insightsNotices":[{"event":"renamed","file":"insights.db","recordedAt":"2026-12-29T10:15:00Z"}]}""")]
    [InlineData("""{"insightsNotices":[{"id":"1","event":"opened","file":"insights.db","recordedAt":"2026-12-29T10:15:00Z"}]}""")]
    [InlineData("""{"insightsNotices":[{"id":"1","event":"renamed","file":"other.db","recordedAt":"2026-12-29T10:15:00Z"}]}""")]
    [InlineData("""{"insightsNotices":[{"id":"1","event":"renamed","file":"insights.db","recordedAt":"yesterday"}]}""")]
    [InlineData("""{"insightsNotices":[{"id":"1","event":"renamed","file":"insights.db"}]}""")]
    public void Run_WithoutProof_TheWholeFolderStays(string notices)
    {
        Write("notices.json", notices);
        ForeignDatabase("insights.db");
        Write("insights.db-wal");
        Write(Copy, "damaged");
        var before = Snapshot(Folder);

        var result = Run();

        result.Left.ShouldBe(["insights"]);
        Snapshot(Folder).ShouldBe(before);
    }

    [Theory]
    [InlineData("foreign")]
    [InlineData("damaged")]
    [InlineData("json")]
    public void Run_AnUnmarkedDatabase_StaysWithItsSideFiles(string kind)
    {
        Write("insights-salt.json", OwnDataRemovalFixture.Salt);
        if (kind == "foreign")
        {
            ForeignDatabase("insights.db");
        }
        else
        {
            Write("insights.db", kind == "json" ? Json : "damaged");
        }

        WriteSides("insights.db");

        ShouldHaveStayed(Run(), "insights.db", "insights.db-wal", "insights.db-shm", "insights.db-journal");
    }

    [Fact]
    public void Run_AnotherApplicationsMark_Stays()
    {
        Write("insights-salt.json", OwnDataRemovalFixture.Salt);
        Database(Path.Combine(Folder, "insights.db"), OwnInsightsFiles.DatabaseApplicationId + 1);

        ShouldHaveStayed(Run(), "insights.db");
    }

    [Fact]
    public void Run_AZeroByteDatabaseGoes_ButItProvesNothingForItsSideFiles()
    {
        Write("insights-salt.json", OwnDataRemovalFixture.Salt);
        Write("insights.db", string.Empty);
        Write("insights.db-wal");

        ShouldHaveStayed(Run(), "insights.db-wal");
    }

    [Fact]
    public void Run_ADatabaseAboveTheContentLimit_GoesByItsMark()
    {
        OurDatabase("insights.db");
        File.Copy(Path.Combine(Folder, "insights.db"), Path.Combine(Folder, Copy));
        foreach (var name in new[] { "insights.db", Copy })
        {
            using var file = File.OpenWrite(Path.Combine(Folder, name));
            file.SetLength(33 * 1024 * 1024);
        }

        ShouldAllBeGone(Run());
    }

    [Theory]
    [InlineData("")]
    [InlineData("damaged")]
    [InlineData("{\"recipe\":")]
    [InlineData("SQLite format 3\0 cut off")]
    public void Run_ACopyThatIsNeitherJsonNorSomebodysDatabase_GoesWithItsSideFiles(string content)
    {
        Write("insights-salt.json", OwnDataRemovalFixture.Salt);
        Write(Copy, content);
        WriteSides(Copy);
        OurDatabase(SecondCopy);
        WriteSides(SecondCopy);

        ShouldAllBeGone(Run());
    }

    [Theory]
    [InlineData("json")]
    [InlineData("json array with a byte order mark")]
    [InlineData("json in UTF-16")]
    [InlineData("foreign")]
    [InlineData("too large to read")]
    public void Run_ACopyThatMayBeSomebodysStaysWithItsSideFiles(string kind)
    {
        Write("insights-salt.json", OwnDataRemovalFixture.Salt);
        switch (kind)
        {
            case "json":
                Write(Copy, Json);
                break;
            case "json array with a byte order mark":
                File.WriteAllText(Path.Combine(Folder, Copy), "[1]", new UTF8Encoding(true));
                break;
            case "json in UTF-16":
                File.WriteAllText(Path.Combine(Folder, Copy), Json, Encoding.Unicode);
                break;
            case "foreign":
                ForeignDatabase(Copy);
                break;
            default:
                using (var file = File.OpenWrite(Path.Combine(Folder, Copy)))
                {
                    file.SetLength(33 * 1024 * 1024);
                }

                break;
        }

        WriteSides(Copy);

        ShouldHaveStayed(Run(), Copy, Copy + "-wal", Copy + "-shm", Copy + "-journal");
    }

    [Theory]
    [InlineData("insights.db-wal")]
    [InlineData("insights.db-shm")]
    [InlineData("insights.db-journal")]
    [InlineData(Copy + "-wal")]
    [InlineData(Copy + "-shm")]
    [InlineData(Copy + "-journal")]
    [InlineData("insights.db.bak")]
    [InlineData("insights.corrupt-mine.db")]
    [InlineData(Copy + ".bak")]
    [InlineData("notes.txt")]
    public void Run_AFileWithoutItsMainFileOrOutsideOurNames_Stays(string name)
    {
        Write("insights-salt.json", OwnDataRemovalFixture.Salt);
        Write(name);

        ShouldHaveStayed(Run(), name);
    }

    [Theory]
    [InlineData("notices.json")]
    [InlineData("notices.json.tmp")]
    public void Run_SomebodyElsesNoticesFile_Stays(string name)
    {
        OurDatabase("insights.db");
        Write(name, "{\"notices\":[]}");

        ShouldHaveStayed(Run(), name);
    }

    [Fact]
    public void Run_AFolderOnOneOfOurNames_Stays()
    {
        Write("insights-salt.json", OwnDataRemovalFixture.Salt);
        Directory.CreateDirectory(Path.Combine(Folder, "insights.db"));
        Write("insights.db-wal");

        ShouldHaveStayed(Run(), "insights.db", "insights.db-wal");
    }

    [Fact]
    public void Run_ADatabaseInUseThatIsReleased_IsRemovedWithItsSideFiles()
    {
        OurDatabase("insights.db");
        Write("insights.db-wal");
        var held = new FileStream(Path.Combine(Folder, "insights.db"), FileMode.Open, FileAccess.Read, FileShare.None);

        var result = Run(wait: _ => held.Dispose());

        ShouldAllBeGone(result);
    }

    [Fact]
    public void Run_ADatabaseThatStaysInUse_IsNamedAndNothingOfItIsDeleted()
    {
        Write("insights-salt.json", OwnDataRemovalFixture.Salt);
        OurDatabase("insights.db");
        Write("insights.db-wal");
        using var held = new FileStream(Path.Combine(Folder, "insights.db"), FileMode.Open, FileAccess.Read, FileShare.None);

        ShouldHaveStayed(Run(), "insights.db", "insights.db-wal");
    }

    [Fact]
    public void Run_AnInsightsFolderThatIsAJunctionToOutside_IsNotFollowed()
    {
        Directory.Delete(Folder);
        Database(Path.Combine(Outside, "insights.db"), OwnInsightsFiles.DatabaseApplicationId);
        File.WriteAllText(Path.Combine(Outside, "notices.json"), Notices());
        var before = Snapshot(Outside);
        Junction(Folder, Outside);

        var result = Run();

        result.Left.ShouldBe(["insights"]);
        Snapshot(Outside).ShouldBe(before);
    }

    [Theory]
    [InlineData("insights.db")]
    [InlineData("notices.json")]
    [InlineData(Copy)]
    public void Run_AJunctionOnOneOfOurNames_StaysAndItsTargetIsKept(string name)
    {
        Write("insights-salt.json", OwnDataRemovalFixture.Salt);
        Database(Path.Combine(Outside, "insights.db"), OwnInsightsFiles.DatabaseApplicationId);
        var before = Snapshot(Outside);
        Junction(Path.Combine(Folder, name), Outside);

        ShouldHaveStayed(Run(), name);
        Snapshot(Outside).ShouldBe(before);
    }

    [Fact]
    public void Run_AFileLinkToADatabaseOutside_ProvesNothingAndStays()
    {
        Database(Path.Combine(Outside, "insights.db"), OwnInsightsFiles.DatabaseApplicationId);
        var before = Snapshot(Outside);
        try
        {
            File.CreateSymbolicLink(Path.Combine(Folder, "insights.db"), Path.Combine(Outside, "insights.db"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Skip("This account may not create file links.");
        }

        Write("insights.db-wal");

        var result = Run();

        result.Left.ShouldBe(["insights"]);
        File.Exists(Path.Combine(Folder, "insights.db-wal")).ShouldBeTrue();
        Snapshot(Outside).ShouldBe(before);
    }

    private void Junction(string link, string target)
    {
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        })!;
        process.WaitForExit();
        process.ExitCode.ShouldBe(0, "the junction could not be made");
        junctions.Add(link);
    }
}
