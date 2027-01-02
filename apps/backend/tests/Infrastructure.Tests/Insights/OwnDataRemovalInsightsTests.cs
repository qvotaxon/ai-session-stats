using System;
using System.Buffers.Binary;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Text;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Infrastructure.Insights;
using SessionInsights.Infrastructure.Tests.Common;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

/// <summary>The uninstall removal over the files of the insights stores (issue #626, correction 6).</summary>
public sealed class OwnDataRemovalInsightsTests
{
    private const string Row = """{"source":"claude","sessionId":"s","saltId":"x","promptId":"p","day":"2026-12-01","schemaVersion":1}""";
    private const string Salt = """{"saltId":"x","salt":"c2FsdA==","schemaVersion":1}""";
    private const string SaltTemp = @"insights\insights-salt.json.0123456789abcdef0123456789abcdef.tmp";

    private readonly OwnDataRemovalFixture f = new();

    [Fact]
    public void Run_RemovesEveryInsightsFileAndFolder()
    {
        f.Add(@"prompts\2026-12.jsonl", Row + "\n");
        f.Add(@"prompts\2026-11.jsonl", Row.Replace("\"schemaVersion\":1", "\"schemaVersion\":2") + "\n");
        f.Add(@"prompts\2026-12.jsonl.tmp", "{\"promptId\":\"half");
        f.Add(@"prompts\cleared.json", OwnDataRemovalFixture.Cleared);
        f.Add(@"prompts\cleared.json.tmp");
        f.Add(@"insights\insights-salt.json", Salt);
        f.Add(SaltTemp);
        f.Add("prompts.lock");
        f.Add("prompts.delete-pending", OwnDataRemovalFixture.Cleared);
        f.Add("prompts.delete-pending.tmp");

        var result = f.Run();

        result.Outcome.ShouldBe(OwnDataRemovalOutcome.Removed);
        result.Left.ShouldBeEmpty();
        f.Files().ShouldBeEmpty();
        f.Has("prompts").ShouldBeFalse();
        f.Has("insights").ShouldBeFalse();
    }

    /// <summary>The delete marker and the withdrawal record of the effort ratings (#629), with their temp files.</summary>
    [Fact]
    public void Run_RemovesTheMarkerAndWithdrawalRecordOfTheRatings()
    {
        f.Add("insights.delete-pending", OwnDataRemovalFixture.Cleared);
        f.Add("insights.delete-pending.tmp", "{\"clear");
        f.Add("insights.withdraw-done", """{"withdrawnAt":"2026-12-29T09:00:00.000Z"}""");
        f.Add("insights.withdraw-done.tmp", "{\"withdr");

        var result = f.Run();

        result.Left.ShouldBeEmpty();
        f.Files().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("insights.delete-pending")]
    [InlineData("insights.delete-pending.tmp")]
    [InlineData("insights.withdraw-done")]
    [InlineData("insights.withdraw-done.tmp")]
    public void Run_SomebodyElsesFileUnderARatingsName_Stays(string path)
    {
        f.Add(path, """{"mine":1}""");

        var result = f.Run();

        f.Has(path).ShouldBeTrue();
        result.Left.ShouldBe([path]);
    }

    [Theory]
    [InlineData(@"prompts\2026-12.jsonl", "{\"recipe\":\"soup\"}")]
    [InlineData(@"prompts\cleared.json", "{\"recipe\":\"soup\"}")]
    [InlineData(@"insights\insights-salt.json", "{\"recipe\":\"soup\"}")]
    [InlineData("prompts.delete-pending", "buy milk")]
    [InlineData("prompts.lock", "buy milk")]
    public void Run_SomebodyElsesFileUnderOurName_StaysAndIsNamed(string path, string content)
    {
        f.Add(path, content);

        var result = f.Run();

        f.Has(path).ShouldBeTrue();
        result.Left.ShouldNotBeEmpty();
    }

    [Fact]
    public void Run_ForeignFileInOurFolders_StaysAndIsNamed()
    {
        f.Add(@"prompts\2026-12.jsonl", Row + "\n");
        f.Add(@"prompts\notes.txt", "mine");
        f.Add(@"insights\insights-salt.json", Salt);
        f.Add(@"insights\notes.txt", "mine");

        var result = f.Run();

        f.Files().Count.ShouldBe(2);
        result.Left.Order().ShouldBe([@"insights\notes.txt", @"prompts\notes.txt"]);
    }

    [Fact]
    public void Run_SomebodyElsesTempFileBesideTheOwnDeleteMarker_StaysAndIsNamed()
    {
        f.Add("prompts.delete-pending", OwnDataRemovalFixture.Cleared);
        f.Add("prompts.delete-pending.tmp", """{"mine":1}""");

        var result = f.Run();

        f.Has("prompts.delete-pending").ShouldBeFalse();
        f.Has("prompts.delete-pending.tmp").ShouldBeTrue();
        result.Left.ShouldBe(["prompts.delete-pending.tmp"]);
        result.Outcome.ShouldBe(OwnDataRemovalOutcome.Incomplete);
    }

    /// <summary>A temp file that the app left half written has no proof of its own, so it goes with the marker beside it.</summary>
    [Fact]
    public void Run_HalfWrittenTempFileBesideTheOwnDeleteMarker_IsRemoved()
    {
        f.Add("prompts.delete-pending", OwnDataRemovalFixture.Cleared);
        f.Add("prompts.delete-pending.tmp", "{\"clear");

        var result = f.Run();

        result.Left.ShouldBeEmpty();
        f.Files().ShouldBeEmpty();
    }

    /// <summary>Damaged or empty files count as the app's own only in a folder that content of ours proves to be the app's.</summary>
    [Theory]
    [InlineData(@"prompts\cleared.json", "{}")]
    [InlineData(@"prompts\2026-12.jsonl.tmp", "")]
    [InlineData(@"insights\insights-salt.json", "{}")]
    [InlineData(@"insights\insights-salt.json.0123456789abcdef0123456789abcdef.tmp", "")]
    public void Run_DamagedLookingFileInAFolderWithoutProof_Stays(string path, string content)
    {
        f.Add(path, content);

        var result = f.Run();

        f.Has(path).ShouldBeTrue();
        result.Left.ShouldNotBeEmpty();
    }

    [Theory]
    [InlineData(@"prompts\2026-11.jsonl")]
    [InlineData(@"prompts\2026-11.jsonl.tmp")]
    [InlineData(@"prompts\cleared.json.tmp")]
    [InlineData(@"insights\insights-salt.json.0123456789abcdef0123456789abcdef.tmp")]
    public void Run_SomebodyElsesContentInOurFolder_StaysAndIsNamed(string path)
    {
        f.Add(@"prompts\2026-12.jsonl", Row + "\n");
        f.Add(@"insights\insights-salt.json", Salt);
        f.Add(path, "{\"recipe\":\"soup\"}\n");

        var result = f.Run();

        f.Files().ShouldHaveSingleItem().ShouldEndWith(path);
        result.Left.ShouldBe([path]);
    }

    [Fact]
    public void Run_EmptyLockBesideSomebodyElsesFolder_Stays()
    {
        f.Add(@"prompts\notes.txt", "mine");
        f.Add("prompts.lock");

        var result = f.Run();

        f.Has("prompts.lock").ShouldBeTrue();
        result.Left.ShouldContain("prompts.lock");
    }

    /// <summary>A file link, which not every account may create on a real disk: here the link test says so.</summary>
    [Fact]
    public void Run_LinkedDatabaseFile_StaysAndProvesNothingForItsSideFiles()
    {
        f.Add(@"insights\insights-salt.json", Salt);
        f.Fs.AddFile(f.At(@"insights\insights.db"), new MockFileData(MarkedHeader()));
        f.Add(@"insights\insights.db-wal", "x");
        f.Links.LinkFromCall[f.At(@"insights\insights.db")] = 1;

        var result = f.Run();

        f.Has(@"insights\insights.db").ShouldBeTrue();
        f.Has(@"insights\insights.db-wal").ShouldBeTrue();
        result.Left.Order().ShouldBe([@"insights\insights.db", @"insights\insights.db-wal"]);
    }

    /// <summary>The trace of our format is for the insights store only (#629): the uninstall keeps such a copy and names it.</summary>
    [Fact]
    public void Run_ACopyThatHasOnlyATraceOfOurs_Stays()
    {
        const string Copy = @"insights\insights.corrupt-20261201T080000Z.db";
        var page = MarkedHeader().Concat(new byte[3996]).ToArray();
        page.AsSpan(68, 4).Clear();
        Encoding.UTF8.GetBytes(DatabaseMigrations.EffortRatingsTable).CopyTo(page.AsSpan(200));
        f.Add(@"insights\insights-salt.json", Salt);
        f.Fs.AddFile(f.At(Copy), new MockFileData(page));
        InsightsFiles.CarriesTrace(f.Fs, f.At(Copy)).ShouldBeTrue();

        var result = f.Run();

        f.Has(Copy).ShouldBeTrue();
        result.Left.ShouldBe([Copy]);
    }

    /// <summary>The start of a SQLite file with our mark: the magic, the page size and <c>application_id</c>.</summary>
    private static byte[] MarkedHeader()
    {
        var header = new byte[100];
        "SQLite format 3\0"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(16), 4096);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(68), OwnInsightsFiles.DatabaseApplicationId);
        return header;
    }

    [Theory]
    [InlineData("prompts")]
    [InlineData("insights")]
    public void Run_LinkedFolder_IsNotFollowed(string folder)
    {
        f.Add(folder + @"\2026-12.jsonl", Row + "\n");
        f.Add(folder + @"\insights-salt.json", Salt);
        f.Links.LinkFromCall[f.At(folder)] = 1;

        var result = f.Run();

        f.Files().Count.ShouldBe(2);
        result.Left.ShouldContain(folder);
    }
}
