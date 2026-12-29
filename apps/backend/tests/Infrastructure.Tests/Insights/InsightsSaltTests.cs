using System;
using System.Collections.Generic;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Insights;
using SessionInsights.Infrastructure.Snapshots;
using SessionInsights.Infrastructure.Tests.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

public sealed class InsightsSaltTests
{
    private const string SaltPath = @"D:\data\insights\insights-salt.json";
    private const string Theirs = """{"saltId":"winner","salt":"c2FsdA==","schemaVersion":1}""";
    private const string Temp = SaltPath + ".0123456789abcdef0123456789abcdef.tmp";

    private readonly MockFileSystem fs = new(new Dictionary<string, MockFileData>(), @"C:\work");

    [Fact]
    public void GetOrCreate_NoSaltAndNoData_CreatesOneThatStays()
    {
        fs.AddFile(@"D:\data\prompts\cleared.json", new MockFileData("""{"clearedAt":"2026-12-01T00:00:00Z","schemaVersion":1}"""));
        var first = Salt().GetOrCreate();

        first.ShouldNotBeNull();
        Salt().GetOrCreate()!.SaltId.ShouldBe(first.SaltId);
        fs.AllFiles.Count(p => p.Contains("insights-salt", StringComparison.Ordinal)).ShouldBe(1);
    }

    [Theory]
    [InlineData(@"D:\data\prompts\2026-12.jsonl", """{"promptId":"p"}""")]
    [InlineData(@"D:\data\prompts\2026-12.jsonl", "cut off")]
    [InlineData(@"D:\data\prompts\2026-12.jsonl.tmp", "")]
    [InlineData(@"D:\data\outcomes\2026-12.jsonl", """{"commandCategory":"dotnet:test"}""")]
    [InlineData(@"D:\data\insights\insights.db", "x")]
    [InlineData(@"D:\data\insights\insights.db-wal", "x")]
    [InlineData(@"D:\data\insights\insights.corrupt-20261201.db", "x")]
    public void GetOrCreate_SaltLostWhileDataExists_PausesAndDeletesNothing(string path, string content)
    {
        fs.AddFile(path, new MockFileData(content));

        Salt().GetOrCreate().ShouldBeNull();

        fs.File.Exists(path).ShouldBeTrue();
        fs.File.Exists(SaltPath).ShouldBeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData("{\"saltId\":\"x\"")]
    [InlineData("""{"saltId":"x","salt":"not base64!","schemaVersion":1}""")]
    [InlineData("""{"saltId":"x","salt":"c2FsdA==","schemaVersion":2}""")]
    public void GetOrCreate_UnreadableSalt_IsNeverReplaced_UntilTheUserStartsANewOne(string content)
    {
        fs.AddFile(SaltPath, new MockFileData(content));

        Salt().GetOrCreate().ShouldBeNull();
        fs.File.ReadAllText(SaltPath).ShouldBe(content);

        var started = Salt().StartNew();

        started.ShouldNotBeNull();
        Salt().GetOrCreate()!.SaltId.ShouldBe(started.SaltId);
    }

    [Fact]
    public void GetOrCreate_AnotherWriterWins_BothSeeItsSaltAndOneFileStays()
    {
        // The winner's file appears between this writer's look and its move.
        var salt = Salt(new HookAccess(() => fs.AddFile(SaltPath, new MockFileData(Theirs))));

        salt.GetOrCreate()!.SaltId.ShouldBe("winner");

        fs.AllFiles.ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData("{\"saltId\":\"ha")]
    [InlineData(Theirs)]
    public void CrashBeforeTheMove_LeavesNoSalt_AndTheTempIsNoData(string leftover)
    {
        fs.AddFile(Temp, new MockFileData(leftover));
        fs.File.Exists(SaltPath).ShouldBeFalse();

        Salt().DeleteLeftoverTemps();
        fs.File.Exists(Temp).ShouldBeFalse();

        Salt().GetOrCreate().ShouldNotBeNull();
    }

    [Fact]
    public void GetOrCreate_ForeignFileUnderTheSaltName_IsRenamedAside()
    {
        fs.AddFile(SaltPath, new MockFileData("{\"recipe\":1}"));

        Salt().GetOrCreate().ShouldNotBeNull();

        fs.File.ReadAllText(@"D:\data\insights\insights-salt.not-from-session-insights.json").ShouldBe("{\"recipe\":1}");
    }

    [Fact]
    public void GetOrCreate_AnotherKindCreatesSaltAndARowBetweenTheLooks_UsesItsSalt()
    {
        var file = new LateSaltFile(fs, () =>
        {
            fs.AddFile(SaltPath, new MockFileData(Theirs));
            fs.AddFile(@"D:\data\prompts\2026-12.jsonl", new MockFileData("""{"promptId":"p"}"""));
        });

        Salt(fileSystem: new HookedFileSystem(fs, file, fs.Directory)).GetOrCreate()!.SaltId.ShouldBe("winner");
    }

    private sealed class LateSaltFile(MockFileSystem fileSystem, Action appear) : MockFile(fileSystem)
    {
        private bool looked;

        public override bool Exists(string? path)
        {
            if (looked || path != SaltPath)
            {
                return base.Exists(path);
            }

            looked = true;
            appear();
            return false;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StartNew_AReadableSalt_IsKept(bool folderCanBeRestricted)
    {
        fs.AddFile(SaltPath, new MockFileData(Theirs));

        var started = Salt(new FakeAccess { Succeeds = folderCanBeRestricted }).StartNew();

        started!.SaltId.ShouldBe("winner");
        fs.File.ReadAllText(SaltPath).ShouldBe(Theirs);
    }

    [Fact]
    public void DeleteLeftoverTemps_AFileThatIsSomebodyElses_Stays()
    {
        fs.AddFile(Temp, new MockFileData("{\"recipe\":1}"));

        Salt().DeleteLeftoverTemps();

        fs.File.ReadAllText(Temp).ShouldBe("{\"recipe\":1}");
    }

    [Fact]
    public void GetOrCreate_AFolderThatCannotBeRestricted_GetsNoSalt()
    {
        Salt(new FakeAccess { Succeeds = false }).GetOrCreate().ShouldBeNull();

        fs.AllFiles.ShouldBeEmpty();
    }

    private InsightsSalt Salt(ISnapshotFolderAccess? access = null, System.IO.Abstractions.IFileSystem? fileSystem = null) => new(
        fileSystem ?? fs, Options.Create(new SessionInsightsOptions { DataRoot = @"D:\data" }), access ?? new FakeAccess(), new ListLogger<InsightsSalt>());

    private sealed class HookAccess(Action hook) : ISnapshotFolderAccess
    {
        public bool TryRestrictToCurrentUser(string folder)
        {
            hook();
            return true;
        }
    }
}
