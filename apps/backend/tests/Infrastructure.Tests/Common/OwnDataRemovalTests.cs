using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using NSubstitute;
using SessionInsights.Infrastructure.Common;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Common.OwnDataRemovalFixture;

namespace SessionInsights.Infrastructure.Tests.Common;

/// <summary>Issue #597: only Session Insights' own files go from a configured data root.</summary>
public sealed class OwnDataRemovalTests
{
    private const string TmpHex = "notifications-state.0123456789abcdef0123456789abcdef.tmp";
    private const string Reports = @"reports\" + SessionId;

    private static readonly (string Name, string Content)[] NoProof = [];
    private static readonly (string, string)[] Marker = [("token.v2", "")];
    private static readonly (string, string)[] SaltProof = [(@"snapshots\salt.json", Salt)];

    public static TheoryData<string, string, string> OwnNames() => new()
    {
        { "consents.json", Consents, "" },
        { "consents.json.tmp", "", "" },
        { "consents.json.tmp", Consents, "" },
        { "consents.json.tmp", "half", "consents" },
        { "consents.unreadable-20261201T100000Z.json", "not json", "" },
        { "CONSENTS.JSON", Consents, "" },
        { "folder-confirmation.key", "k", "" },
        { "folder-confirmation.key.tmp", "k", "" },
        { "snapshots.clear-pending", "x", "" },
        { "snapshots.clear-pending.tmp", "x", "" },
        { "claude-allowance.json.1234.tmp", "x", "" },
        { TmpHex, "x", "" },
        { "snapshots.lock", "", "" },
        { "token.v2", "", "" },
        { "token", Token, "marker" },
        { "settings.json", """{"Terminal":"pwsh"}""", "" },
        { "notifications.json", """{"enabled":true}""", "marker" },
        { "excluded-sessions.json", "[\"" + SessionId + "\"]", "" },
        { "excluded-sessions.json.tmp", "", "" },
        { "excluded-sessions.json.tmp", "[\"" + SessionId + "\"]", "" },
        { "excluded-sessions.json.tmp", "half", "excluded" },
        { "claude-allowance.json", """{"updatedAt":"2026-12-01T10:00:00Z","fiveHour":null,"sevenDay":{"usedPercentage":1}}""", "" },
        { "notifications-state.json", """{"windowsState":"Enabled"}""", "" },
        { @"snapshots\salt.json", Salt, "" },
        { @"snapshots\salt.json.tmp", "x", "salt" },
        { @"snapshots\cleared.json", Cleared, "" },
        { @"snapshots\cleared.json.tmp", "x", "salt" },
        { @"snapshots\index.json", "{}", "salt" },
        { @"snapshots\index.json.tmp", "x", "salt" },
        { @"snapshots\write-pending.json", "x", "salt" },
        { @"snapshots\write-pending.json.tmp", "x", "salt" },
        { @"snapshots\2026-12.jsonl", ContributionLine, "" },
        { @"snapshots\2026-12.jsonl.tmp", "x", "salt" },
        { @"snapshots\names\2026-12.jsonl", NameLine, "" },
        { @"snapshots\names\2026-12.jsonl.tmp", "x", "salt" },
        { Reports + @"\v1.json", Report, "" },
        { Reports + @"\v1.md", "# r", "report" },
        { @"logs\session-insights-20261223.log", "x", "" },
        { @"logs\session-insights-20261223_001.log", "x", "" },
    };

    [Theory]
    [MemberData(nameof(OwnNames))]
    public void Run_OwnName_IsRemovedAndTheRootStays(string name, string content, string proof)
    {
        var f = new OwnDataRemovalFixture();
        f.Add(name, content);
        var proofs = proof switch
        {
            "marker" => Marker,
            "salt" => SaltProof,
            "consents" => [("consents.json", Consents)],
            "report" => [(Reports + @"\v1.json", Report)],
            "excluded" => [("excluded-sessions.json", "[\"" + SessionId + "\"]")],
            _ => NoProof,
        };
        foreach (var (file, text) in proofs)
        {
            f.Add(file, text);
        }

        var result = f.Run();

        result.Left.ShouldBeEmpty();
        result.Outcome.ShouldBe(OwnDataRemovalOutcome.Removed);
        result.Folder.ShouldBe(f.Root);
        f.Fs.Directory.GetFileSystemEntries(f.Root).ShouldBeEmpty();
        f.Fs.Directory.Exists(f.Root).ShouldBeTrue();
    }

    private static readonly (string Path, string Content)[] OwnTree =
    [
        ("consents.json", Consents), ("consents.json.tmp", ""), ("consents.unreadable-20261201T100000Z.json", "x"),
        ("folder-confirmation.key", "k"), ("folder-confirmation.key.tmp", "k"), ("snapshots.lock", ""), ("snapshots.clear-pending", "x"),
        ("snapshots.clear-pending.tmp", "x"), ("token.v2", ""), ("token", Token), ("settings.json", """{"Terminal":"cmd"}"""),
        ("notifications.json", """{"enabled":false}"""), ("excluded-sessions.json", "[\"" + SessionId + "\"]"),
        ("claude-allowance.json", """{"updatedAt":"a","fiveHour":null,"sevenDay":null}"""), ("claude-allowance.json.77.tmp", "x"),
        ("notifications-state.json", """{"windowsState":"Enabled"}"""), (TmpHex, "x"),
        (@"snapshots\salt.json", Salt), (@"snapshots\salt.json.tmp", "x"), (@"snapshots\cleared.json", Cleared),
        (@"snapshots\cleared.json.tmp", "x"), (@"snapshots\index.json", "{}"), (@"snapshots\index.json.tmp", "x"),
        (@"snapshots\write-pending.json", "x"), (@"snapshots\write-pending.json.tmp", "x"), (@"snapshots\2026-12.jsonl", ContributionLine),
        (@"snapshots\2026-12.jsonl.tmp", "x"), (@"snapshots\names\2026-12.jsonl", NameLine), (@"snapshots\names\2026-12.jsonl.tmp", "x"),
        (Reports + @"\v1.json", Report), (Reports + @"\v1.md", "# r"), (@"logs\session-insights-20261223.log", "x"),
        (@"logs\session-insights-20261223_001.log", "x"),
    ];

    private static readonly string[] AlmostOwnNames =
    [
        "token.tmp", "token.txt", "settings.json.tmp", "consents.unreadable-old.json", "claude-allowance.json.tmp",
        "claude-allowance.json.old.tmp", "notifications-state.old.tmp", "folder-confirmation.key.bak", @"logs\app.log",
        @"logs\session-insights-notes.log", @"reports\2026\v1.json", @"reports\2026\v1.md", Reports + @"\notes.md",
        Reports + @"\v1.txt", Reports + @"\v9.md", @"snapshots\2026-13.jsonl", @"snapshots\notes.jsonl",
        @"snapshots\names\notes.jsonl", @"snapshots\old\2026-12.jsonl", @"snapshots\2020-01.jsonl", @"snapshots\names\2020-01.jsonl",
        @"prompts\ideas.md", @"prompts\2026-12.jsonl", @"insights\insights.db",
    ];

    public static TheoryData<string, string> Roots() => new()
    {
        { @"D:\data", @"D:\data-sibling" },
        { @"D:\", @"E:\beside" },
        { @"C:\Users\u", @"C:\Users\other" },
        { @"C:\Users\u\AppData\Local", @"C:\Users\u\AppData\Roaming" },
    };

    /// <summary>The same names beside the root, and in the default folder: none of them may be touched.</summary>
    private static void AddNeighbours(OwnDataRemovalFixture f, string sibling)
    {
        foreach (var (path, content) in OwnTree)
        {
            f.Fs.AddFile(f.Fs.Path.Combine(sibling, path), new MockFileData(content));
            f.Fs.AddFile(f.Fs.Path.Combine(Default, path), new MockFileData(content));
        }
    }

    [Theory]
    [MemberData(nameof(Roots))]
    public void Run_OwnDataBetweenForeignFiles_RemovesExactlyTheOwnFiles(string root, string sibling)
    {
        var f = new OwnDataRemovalFixture(root);
        AddNeighbours(f, sibling);
        foreach (var name in AlmostOwnNames)
        {
            // Foreign content, in the text of another tool.
            f.Add(name, "mine");
        }

        foreach (var (path, content) in OwnTree)
        {
            f.Add(path, content);
        }

        var files = f.Files().Except(OwnTree.Select(o => f.At(o.Path)), StringComparer.OrdinalIgnoreCase).ToList();
        var folders = f.Folders();

        var result = f.Run();

        f.Files().ShouldBe(files);
        f.Folders().ShouldBe(folders);
        result.Outcome.ShouldBe(OwnDataRemovalOutcome.Incomplete);

        // Nothing is asserted about naming files under prompts and insights: #252 may start to name them.
        result.Left.Where(l => !l.StartsWith("prompts", StringComparison.Ordinal) && !l.StartsWith("insights", StringComparison.Ordinal))
            .ShouldBe(
                [
                    Reports + @"\v9.md", @"snapshots\2020-01.jsonl", @"snapshots\2026-13.jsonl", @"snapshots\names\2020-01.jsonl",
                    @"snapshots\names\notes.jsonl", @"snapshots\notes.jsonl", @"snapshots\old",
                ],
                ignoreOrder: true);
    }

    [Theory]
    [MemberData(nameof(Roots))]
    public void Run_OnlyForeignFilesWithOurNames_DeletesNothing(string root, string sibling)
    {
        var f = new OwnDataRemovalFixture(root);
        AddNeighbours(f, sibling);
        (string Path, string Content)[] foreign =
        [
            ("token", "hello"), ("settings.json", """{"Terminal":"pwsh","theme":"dark"}"""), ("notifications.json", """{"enabled":true}"""),
            ("consents.json", """{"mine":1}"""), ("consents.json.tmp", "x"), ("excluded-sessions.json", """["abc"]"""),
            ("claude-allowance.json", """{"updatedAt":"a","fiveHour":null,"sevenDay":null,"extra":1}"""),
            ("notifications-state.json", """{"windowsState":"On","extra":1}"""), ("snapshots.lock", ""),
            (@"snapshots\index.json", "{}"), (@"snapshots\salt.json", """{"saltId":"x"}"""), (@"snapshots\cleared.json", "{}"),
            (@"snapshots\cleared.json.tmp", "x"), (@"snapshots\2026-12.jsonl", "mine"),
            (Reports + @"\v1.json", """{"sessionId":"another","version":1}"""), (Reports + @"\v1.md", "mine"), ("logs", "mine"),
        ];
        foreach (var (path, content) in foreign)
        {
            f.Add(path, content);
        }

        f.AddFolder(@"snapshots\names");
        f.AddFolder("folder-confirmation.key");
        var files = f.Files();
        var folders = f.Folders();

        var result = f.Run();

        f.Files().ShouldBe(files);
        f.Folders().ShouldBe(folders);
        result.Left.ShouldBe(
            [
                "claude-allowance.json", "consents.json", "consents.json.tmp", "excluded-sessions.json", "folder-confirmation.key", "logs",
                "notifications-state.json", "notifications.json", Reports + @"\v1.json", Reports + @"\v1.md", "settings.json", "snapshots",
                "snapshots.lock", "token",
            ],
            ignoreOrder: true);
    }

    /// <summary>One decoy per content check, each with the proof that would let it go if the check were off.</summary>
    public static TheoryData<string, string, string> Decoys() => new()
    {
        { "token", "hello", "marker" },
        { "token", Token + "a", "marker" },
        { "token", "!bcdefghijklmnopqrstuvwxyzABCDEFGHIJ0123-_9", "marker" },
        { "token", Token, "" },
        { "token.v2", "x", "" },
        { "notifications.json", """{"enabled":true,"sound":1}""", "marker" },
        { "notifications.json", """{"enabled":"yes"}""", "marker" },
        { "notifications.json", """{"enabled":true}""", "" },
        { "settings.json", "{}", "" },
        { "settings.json", """{"Terminal":"bash"}""", "" },
        { "settings.json", """{"terminal":"pwsh"}""", "" },
        { "consents.json", """{"schemaVersion":"1","kinds":{}}""", "" },
        { "consents.json", """{"schemaVersion":1,"kinds":[]}""", "" },
        { "consents.json.tmp", "x", "" },
        { "snapshots.lock", "x", "" },
        { "excluded-sessions.json", "{}", "" },
        { "excluded-sessions.json", "[1]", "" },
        { "excluded-sessions.json.tmp", "x", "" },
        { "claude-allowance.json", "{}", "" },
        { "notifications-state.json", """{"windowsState":1}""", "" },
        { "notifications-state.json", "not json", "" },
        { @"snapshots\salt.json", """{"saltId":"x","salt":"not base64!"}""", "" },
        { @"snapshots\salt.json", """{"saltId":"","salt":"c2FsdA=="}""", "" },
        { @"snapshots\cleared.json", """{"clearedAt":"2026-12-01T10:00:00Z"}""", "" },
        { @"snapshots\cleared.json", """{"clearedAt":"soon","schemaVersion":1}""", "" },
        { @"snapshots\index.json", """{"entries":{},"sessions":{}}""", "" },
        { @"snapshots\2026-12.jsonl", NameLine, "" },
        { @"snapshots\2026-12.jsonl", ContributionLine, "not-a-month" },
        { @"snapshots\names\2026-12.jsonl", ContributionLine, "" },
        { @"snapshots\2026-12.jsonl.tmp", ContributionLine, "" },
        { Reports + @"\v2.json", Report, "" },
        { Reports + @"\v1.json", """{"version":1}""", "" },
    };

    [Theory]
    [MemberData(nameof(Decoys))]
    public void Run_ForeignContentOnOurName_StaysAndIsNamed(string name, string content, string proof)
    {
        var f = new OwnDataRemovalFixture();
        if (proof == "not-a-month")
        {
            name = @"snapshots\2026-00.jsonl";
        }

        f.Add(name, content);
        if (proof == "marker")
        {
            f.Add("token.v2");
        }

        var result = f.Run();

        f.Has(name).ShouldBeTrue();
        result.Left.ShouldContain(name.StartsWith("snapshots\\", StringComparison.Ordinal) ? "snapshots" : name);
        result.Outcome.ShouldBe(OwnDataRemovalOutcome.Incomplete);
    }

    [Theory]
    [InlineData(@"snapshots\salt.json", Salt)]
    [InlineData(@"snapshots\cleared.json", Cleared)]
    [InlineData(@"snapshots\2026-11.jsonl", "junk\n" + ContributionLine)]
    [InlineData(@"snapshots\names\2026-11.jsonl", NameLine)]
    public void Run_OneProofThatSnapshotsIsOurs_RemovesItsUncheckedFiles(string proof, string content)
    {
        var f = new OwnDataRemovalFixture();
        f.Add(proof, content);
        f.Add(@"snapshots\index.json", "{}");

        f.Run().Left.ShouldBeEmpty();

        f.Has("snapshots").ShouldBeFalse();
    }

    [Fact]
    public void Run_EmptyFoldersThatWereThere_Stay()
    {
        var f = new OwnDataRemovalFixture();
        f.AddFolder("snapshots");
        f.AddFolder("reports");
        f.AddFolder("logs");

        var result = f.Run();

        result.Outcome.ShouldBe(OwnDataRemovalOutcome.Removed);
        result.Left.ShouldBeEmpty();
        f.Fs.Directory.GetDirectories(f.Root).Length.ShouldBe(3);
    }

    [Fact]
    public void Run_EmptyNamesFolderInOurSnapshots_GoesWithIt()
    {
        var f = new OwnDataRemovalFixture();
        f.Add(@"snapshots\salt.json", Salt);
        f.AddFolder(@"snapshots\names");

        f.Run().Left.ShouldBeEmpty();

        f.Has("snapshots").ShouldBeFalse();
    }

    [Fact]
    public void Run_FilesHeldOnTheFirstTry_AreRemovedByTheRetryWithoutANewCheck()
    {
        var f = new OwnDataRemovalFixture();
        f.Add(@"snapshots\salt.json", Salt);
        f.Add(@"snapshots\2026-12.jsonl", ContributionLine);
        f.Add(@"snapshots\index.json", "{}");
        f.Add("token.v2");
        f.Add("token", Token);
        string[] held = [@"snapshots\2026-12.jsonl", @"snapshots\index.json", "token"];
        Hold(f, held);
        f.OnWait = _ => Release(f, held);

        var result = f.Run();

        result.Left.ShouldBeEmpty();
        result.Outcome.ShouldBe(OwnDataRemovalOutcome.Removed);
        f.Fs.Directory.GetFileSystemEntries(f.Root).ShouldBeEmpty();
        f.Waits.ShouldBe([TimeSpan.FromSeconds(1)]);
    }

    private static void Hold(OwnDataRemovalFixture f, params string[] names)
    {
        foreach (var name in names)
        {
            f.Fs.GetFile(f.At(name)).AllowedFileShare = FileShare.Read;
        }
    }

    private static void Release(OwnDataRemovalFixture f, string[] names)
    {
        foreach (var name in names.Where(n => f.Fs.File.Exists(f.At(n))))
        {
            f.Fs.GetFile(f.At(name)).AllowedFileShare = FileShare.ReadWrite | FileShare.Delete;
        }
    }

    [Fact]
    public void Run_FileThatCannotBeDeleted_IsNamedAfterFiveRetriesAndTheRestIsGone()
    {
        var f = new OwnDataRemovalFixture();
        f.Add(@"logs\session-insights-20261223.log", "x");
        f.Add("consents.json", Consents);
        Hold(f, @"logs\session-insights-20261223.log");

        var result = f.Run();

        result.Outcome.ShouldBe(OwnDataRemovalOutcome.Incomplete);
        result.Left.ShouldBe([@"logs\session-insights-20261223.log"]);
        f.Waits.Count.ShouldBe(5);
        f.Has("consents.json").ShouldBeFalse();
    }

    private static IOException SharingViolation() => new("in use", unchecked((int)0x80070020));

    /// <summary>The mock file system, with reads and folder deletes that fail as the test says, and a count of the reads per file.</summary>
    private static IFileSystem Faulty(
        MockFileSystem inner, Func<string, Exception?>? read = null, Func<string, Exception?>? deleteFolder = null, Dictionary<string, int>? reads = null)
    {
        T Read<T>(string path, Func<string, T> real)
        {
            if (reads is not null)
            {
                reads[path] = reads.GetValueOrDefault(path) + 1;
            }

            return read?.Invoke(path) is { } error ? throw error : real(path);
        }

        var file = Substitute.For<IFile>();
        file.GetAttributes(Arg.Any<string>()).Returns(call => inner.File.GetAttributes(call.Arg<string>()));
        file.Exists(Arg.Any<string>()).Returns(call => inner.File.Exists(call.Arg<string>()));
        file.ReadAllText(Arg.Any<string>()).Returns(call => Read(call.Arg<string>(), inner.File.ReadAllText));
        file.ReadLines(Arg.Any<string>()).Returns(call => Read(call.Arg<string>(), inner.File.ReadLines));
        file.When(f => f.Delete(Arg.Any<string>())).Do(call => inner.File.Delete(call.Arg<string>()));
        var directory = Substitute.For<IDirectory>();
        directory.GetFileSystemEntries(Arg.Any<string>()).Returns(call => inner.Directory.GetFileSystemEntries(call.Arg<string>()));
        directory.Exists(Arg.Any<string>()).Returns(call => inner.Directory.Exists(call.Arg<string>()));
        directory.When(d => d.Delete(Arg.Any<string>())).Do(call =>
        {
            if (deleteFolder?.Invoke(call.Arg<string>()) is { } error)
            {
                throw error;
            }

            inner.Directory.Delete(call.Arg<string>());
        });
        var fs = Substitute.For<IFileSystem>();
        fs.File.Returns(file);
        fs.Directory.Returns(directory);
        fs.Path.Returns(inner.Path);
        fs.FileInfo.Returns(inner.FileInfo);
        fs.DirectoryInfo.Returns(inner.DirectoryInfo);
        return fs;
    }

    private static string[] Months(OwnDataRemovalFixture f)
    {
        f.Add(@"snapshots\salt.json", Salt);
        var names = Enumerable.Range(1, 12).Select(month => $@"snapshots\2026-{month:00}.jsonl").ToArray();
        foreach (var name in names)
        {
            f.Add(name, ContributionLine);
        }

        return names;
    }

    [Fact]
    public void Run_ManyReadsInUse_AreTriedTogetherAtMostFiveTimesAndTheRestGoes()
    {
        var f = new OwnDataRemovalFixture();
        var months = Months(f);
        f.Add("consents.json", Consents);
        f.FileSystem = Faulty(f.Fs, path => path.EndsWith(".jsonl", StringComparison.Ordinal) ? SharingViolation() : null);

        var result = f.Run();

        f.Waits.ShouldBe(Enumerable.Repeat(TimeSpan.FromSeconds(1), 5));
        result.Left.ShouldBe(months, ignoreOrder: true);
        f.Has("consents.json").ShouldBeFalse();
        f.Has(@"snapshots\salt.json").ShouldBeFalse();
    }

    [Fact]
    public void Run_ReadsInUseThatAreReleased_AreAllRemoved()
    {
        var f = new OwnDataRemovalFixture();
        Months(f);
        f.Add("consents.json", Consents);
        f.Add("snapshots.lock");
        f.FileSystem = Faulty(f.Fs, path => f.Waits.Count < 3 && !path.EndsWith("salt.json", StringComparison.Ordinal) ? SharingViolation() : null);

        var result = f.Run();

        result.Left.ShouldBeEmpty();
        f.Waits.Count.ShouldBe(3);
        f.Fs.Directory.GetFileSystemEntries(f.Root).ShouldBeEmpty();
    }

    [Fact]
    public void Run_OnlyProofInUseAtFirst_TheDecisionFollowsTheLaterVerdict()
    {
        var f = new OwnDataRemovalFixture();
        f.Add(@"snapshots\salt.json", Salt);
        f.Add("snapshots.lock");
        f.FileSystem = Faulty(f.Fs, _ => f.Waits.Count < 2 ? SharingViolation() : null);

        f.Run().Left.ShouldBeEmpty();

        f.Fs.Directory.GetFileSystemEntries(f.Root).ShouldBeEmpty();
    }

    public static TheoryData<Exception> OtherReadFailures() => new() { new IOException("cannot fetch"), new UnauthorizedAccessException() };

    [Theory]
    [MemberData(nameof(OtherReadFailures), DisableDiscoveryEnumeration = true)]
    public void Run_ReadThatFailsForAnotherReason_IsNotTriedAgain(Exception error)
    {
        var f = new OwnDataRemovalFixture();
        f.Add("consents.json", Consents);
        f.FileSystem = Faulty(f.Fs, _ => error);

        var result = f.Run();

        result.Left.ShouldBe(["consents.json"]);
        f.Waits.ShouldBeEmpty();
    }

    [Fact]
    public void Run_EachFile_IsReadOnce()
    {
        var f = new OwnDataRemovalFixture();
        Months(f);
        f.Add(@"snapshots\names\2026-12.jsonl", NameLine);
        f.Add(Reports + @"\v1.json", Report);
        f.Add(Reports + @"\v1.md", "r");
        f.Add("token.v2");
        f.Add("token", Token);
        var reads = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        f.FileSystem = Faulty(f.Fs, reads: reads);

        f.Run().Left.ShouldBeEmpty();

        reads.Where(r => r.Value > 1).ShouldBeEmpty();
    }

    private static readonly string[] Sessions = [SessionId, "11111111-1111-1111-1111-111111111111", "22222222-2222-2222-2222-222222222222"];

    private static void AddReports(OwnDataRemovalFixture f)
    {
        foreach (var id in Sessions)
        {
            f.Add($@"reports\{id}\v1.json", "{\"sessionId\":\"" + id + "\",\"version\":1}");
        }
    }

    [Fact]
    public void Run_ManyFoldersThatCannotBeDeleted_AreTriedTogetherAtMostFiveTimes()
    {
        var f = new OwnDataRemovalFixture();
        AddReports(f);
        f.FileSystem = Faulty(f.Fs, deleteFolder: path => Sessions.Any(path.EndsWith) ? new IOException("held") : null);

        var result = f.Run();

        f.Waits.Count.ShouldBe(5);
        result.Left.ShouldBe(Sessions.Select(id => @"reports\" + id), ignoreOrder: true);
    }

    [Fact]
    public void Run_FolderReleasedOnARetry_ItsParentGoesToo()
    {
        var f = new OwnDataRemovalFixture();
        AddReports(f);
        f.FileSystem = Faulty(f.Fs, deleteFolder: path => f.Waits.Count == 0 && path.EndsWith(SessionId, StringComparison.Ordinal) ? new IOException("held") : null);

        f.Run().Left.ShouldBeEmpty();

        f.Has("reports").ShouldBeFalse();
    }

    [Fact]
    public void Run_EverythingHeldAtOnce_WaitsAtMostFifteenSeconds()
    {
        var f = new OwnDataRemovalFixture();
        var months = Months(f);
        AddReports(f);
        foreach (var month in months)
        {
            f.Add($@"logs\session-insights-202612{month[^8..^6]}.log", "x");
        }

        Hold(f, [.. f.Fs.Directory.GetFiles(f.At("logs")).Select(p => f.Fs.Path.GetRelativePath(f.Root, p))]);
        f.FileSystem = Faulty(
            f.Fs,
            path => path.EndsWith(".jsonl", StringComparison.Ordinal) ? SharingViolation() : null,
            path => Sessions.Any(path.EndsWith) ? new IOException("held") : null);
        ((IFile)f.FileSystem.File).When(x => x.Delete(Arg.Is<string>(p => p.EndsWith(".log")))).Do(_ => throw new IOException("held"));

        f.Run().Outcome.ShouldBe(OwnDataRemovalOutcome.Incomplete);

        f.Waits.Count.ShouldBe(15);
    }

    private const int Limit = 32 * 1024 * 1024;

    /// <summary>The content the app writes, padded with blank space to a length.</summary>
    private static string Padded(string content, int length) => content + new string(' ', length - content.Length);

    [Theory]
    [InlineData("settings.json", """{"Terminal":"pwsh"}""")]
    [InlineData("consents.json", Consents)]
    [InlineData("token", Token)]
    [InlineData(@"snapshots\2026-12.jsonl", ContributionLine + "\n")]
    [InlineData(@"snapshots\salt.json", Salt)]
    public void Run_FileAboveTheSizeLimit_IsNotReadAndStays(string name, string content)
    {
        var f = new OwnDataRemovalFixture();
        f.Add("token.v2");
        f.Add(name, Padded(content, Limit + 1));

        var result = f.Run();

        f.Has(name).ShouldBeTrue();
        result.Left.ShouldBe([name.StartsWith("snapshots", StringComparison.Ordinal) ? "snapshots" : name]);
    }

    [Fact]
    public void Run_FileAtTheSizeLimit_IsRemoved()
    {
        var f = new OwnDataRemovalFixture();
        f.Add("consents.json", Padded(Consents, Limit));

        f.Run().Left.ShouldBeEmpty();

        f.Has("consents.json").ShouldBeFalse();
    }

    [Theory]
    [InlineData("consents.json.tmp")]
    [InlineData("token.v2")]
    [InlineData(@"snapshots\notes.txt")]
    public void Run_EntryThatIsGoneBeforeItsCheck_IsNotNamed(string name)
    {
        var f = new OwnDataRemovalFixture();
        f.Add(@"snapshots\salt.json", Salt);
        f.Add(name, "x");
        f.Links.OnTest = path =>
        {
            // The salt is tested after every folder above the entry is listed, so the entry vanishes between listing and check.
            if (path == f.At(@"snapshots\salt.json") && f.Fs.File.Exists(f.At(name)))
            {
                f.Fs.File.Delete(f.At(name));
            }
        };

        var result = f.Run();

        result.Left.ShouldBeEmpty();
        result.Outcome.ShouldBe(OwnDataRemovalOutcome.Removed);
    }

    [Fact]
    public void Run_FileThatIsGoneWhenItIsRead_IsNotNamed()
    {
        var f = new OwnDataRemovalFixture();
        f.Add("consents.json", Consents);
        f.FileSystem = Faulty(f.Fs, path =>
        {
            f.Fs.File.Delete(path);
            return new FileNotFoundException();
        });

        var result = f.Run();

        result.Left.ShouldBeEmpty();
        result.Outcome.ShouldBe(OwnDataRemovalOutcome.Removed);
    }

    [Fact]
    public void Run_NamesThatIsALinkToOurFiles_DoesNotProveTheSnapshotsFolder()
    {
        var f = new OwnDataRemovalFixture();
        f.Add(@"snapshots\index.json", "{}");
        f.Add(@"snapshots\names\2026-12.jsonl", NameLine);
        f.Links.LinkFromCall[f.At(@"snapshots\names")] = 1;

        var result = f.Run();

        result.Left.ShouldBe(["snapshots"]);
        f.Has(@"snapshots\index.json").ShouldBeTrue();
        f.Has(@"snapshots\names\2026-12.jsonl").ShouldBeTrue();
    }

    [Fact]
    public void Run_ProofFileInUse_IsReadAgain()
    {
        var f = new OwnDataRemovalFixture();
        f.Add("consents.json", Consents);
        f.Fs.GetFile(f.At("consents.json")).AllowedFileShare = FileShare.None;
        f.OnWait = _ => Release(f, ["consents.json"]);

        f.Run().Left.ShouldBeEmpty();
    }

    [Fact]
    public void Run_MissingFolderBelowTheDefaultWithoutALink_IsNotConfigured()
    {
        var f = new OwnDataRemovalFixture();
        f.Root = Default + @"\gone\data";

        f.Run().Outcome.ShouldBe(OwnDataRemovalOutcome.NotConfigured);
    }

    [Theory]
    [InlineData(Default)]
    [InlineData(@"c:\users\U\appdata\local\SESSIONINSIGHTS")]
    [InlineData(Default + @"\")]
    [InlineData(Default + @"\app\..")]
    [InlineData(Default + @"\data")]
    [InlineData(null)]
    [InlineData("  ")]
    public void Run_DefaultFolderOrBelow_TouchesNothing(string? root)
    {
        var f = new OwnDataRemovalFixture();
        f.Fs.AddFile(Default + @"\consents.json", new MockFileData(Consents));
        f.Fs.AddFile(Default + @"\data\consents.json", new MockFileData(Consents));
        f.Root = root!;
        var files = f.Files();

        var result = f.Run();

        result.Outcome.ShouldBe(OwnDataRemovalOutcome.NotConfigured);
        result.Folder.ShouldBeNull();
        f.Files().ShouldBe(files);
    }

    [Fact]
    public void Run_FolderBesideTheDefaultWithTheSamePrefix_IsConfigured()
    {
        var f = new OwnDataRemovalFixture(Default + "2");
        f.Add("consents.json", Consents);

        f.Run().Outcome.ShouldBe(OwnDataRemovalOutcome.Removed);

        f.Has("consents.json").ShouldBeFalse();
    }

    [Fact]
    public void Run_FolderBelowTheDefaultByNameButReallyElsewhere_IsConfigured()
    {
        var f = new OwnDataRemovalFixture(Default + @"\data");
        f.Links.FinalPaths[f.Root] = @"D:\elsewhere";
        f.Add("consents.json", Consents);

        f.Run().Outcome.ShouldBe(OwnDataRemovalOutcome.Removed);

        f.Has("consents.json").ShouldBeFalse();
    }

    [Theory]
    [InlineData("data")]
    [InlineData("D:data")]
    [InlineData(@"\data")]
    public void Run_ValueThatIsNotFullyQualified_IsUnreachableAndDeletesNothing(string value)
    {
        var f = new OwnDataRemovalFixture();
        f.Root = value;
        f.Fs.AddFile(f.Fs.Path.Combine(f.Fs.Path.GetFullPath(value), "consents.json"), new MockFileData(Consents));
        var files = f.Files();

        var result = f.Run();

        result.Outcome.ShouldBe(OwnDataRemovalOutcome.Unreachable);
        result.Folder.ShouldBe(value);
        f.Files().ShouldBe(files);
    }

    [Theory]
    [InlineData(@"D:\not\there", nameof(OwnDataRemovalOutcome.Removed))]
    [InlineData(@"Q:\data", nameof(OwnDataRemovalOutcome.Unreachable))]
    public void Run_RootThatIsNotThere_IsRemovedOnlyOnADriveThatExists(string root, string outcome)
    {
        var f = new OwnDataRemovalFixture();
        f.Root = root;

        f.Run().Outcome.ToString().ShouldBe(outcome);
    }

    /// <summary>The mock file system, with one folder that cannot be listed.</summary>
    private static IFileSystem Unlistable(MockFileSystem inner, string folder)
    {
        var directory = Substitute.For<IDirectory>();
        directory.GetFileSystemEntries(Arg.Any<string>()).Returns(call => string.Equals(call.Arg<string>(), folder, StringComparison.OrdinalIgnoreCase)
            ? throw new UnauthorizedAccessException()
            : inner.Directory.GetFileSystemEntries(call.Arg<string>()));
        directory.When(d => d.Delete(Arg.Any<string>())).Do(call => inner.Directory.Delete(call.Arg<string>()));
        var fs = Substitute.For<IFileSystem>();
        fs.Directory.Returns(directory);
        fs.File.Returns(inner.File);
        fs.Path.Returns(inner.Path);
        fs.FileInfo.Returns(inner.FileInfo);
        fs.DirectoryInfo.Returns(inner.DirectoryInfo);
        return fs;
    }

    [Fact]
    public void Run_RootThatCannotBeListed_IsUnreachable()
    {
        var f = new OwnDataRemovalFixture();
        f.Add("consents.json", Consents);
        f.FileSystem = Unlistable(f.Fs, f.Root);

        var result = f.Run();

        result.Outcome.ShouldBe(OwnDataRemovalOutcome.Unreachable);
        f.Has("consents.json").ShouldBeTrue();
    }

    [Theory]
    [InlineData("snapshots")]
    [InlineData(@"snapshots\names")]
    [InlineData("reports")]
    [InlineData(Reports)]
    [InlineData("logs")]
    public void Run_SubfolderThatCannotBeListed_IsNamedAndTheRestGoes(string folder)
    {
        var f = new OwnDataRemovalFixture();
        f.Add("consents.json", Consents);
        f.Add(@"snapshots\salt.json", Salt);
        f.Add(@"snapshots\names\2026-12.jsonl", NameLine);
        f.Add(Reports + @"\v1.json", Report);
        f.Add(@"logs\session-insights-20261223.log", "x");
        f.FileSystem = Unlistable(f.Fs, f.At(folder));

        var result = f.Run();

        result.Outcome.ShouldBe(OwnDataRemovalOutcome.Incomplete);
        result.Left.ShouldBe([folder]);
        f.Has("consents.json").ShouldBeFalse();
    }

    [Theory]
    [InlineData("token", "token")]
    [InlineData(@"snapshots\2026-12.jsonl", @"snapshots\2026-12.jsonl")]
    [InlineData(Reports + @"\v1.json", Reports + @"\v1.json")]
    [InlineData("snapshots", "snapshots")]
    [InlineData(@"snapshots\names", @"snapshots\names")]
    [InlineData("reports", "reports")]
    [InlineData("logs", "logs")]
    public void Run_Link_StaysAndIsNamed(string link, string named)
    {
        var f = OwnTreeFixture();
        f.Links.LinkFromCall[f.At(link)] = 1;

        var result = f.Run();

        result.Left.ShouldContain(named);
        result.Outcome.ShouldBe(OwnDataRemovalOutcome.Incomplete);
        f.Has(link).ShouldBeTrue();
    }

    [Theory]
    [InlineData("token", "token")]
    [InlineData("snapshots", @"snapshots\2026-12.jsonl")]
    public void Run_EntryThatBecomesALinkAfterTheDecision_Stays(string link, string stays)
    {
        var f = OwnTreeFixture();
        // The first test of an entry is part of the decision; a folder is tested once before it is listed.
        f.Links.LinkFromCall[f.At(link)] = 2;

        var result = f.Run();

        result.Left.ShouldContain(stays);
        f.Has(stays).ShouldBeTrue();
    }

    private static OwnDataRemovalFixture OwnTreeFixture()
    {
        var f = new OwnDataRemovalFixture();
        foreach (var (path, content) in OwnTree)
        {
            f.Add(path, content);
        }

        return f;
    }

    [Theory]
    [InlineData(@"\\?\D:\data\folder", false)]
    [InlineData(@"\\?\E:\other\folder", true)]
    [InlineData(null, true)]
    public void IsLink_FolderWithTheReparseAttribute_DependsOnItsFinalPath(string? final, bool link)
    {
        var fs = new MockFileSystem();
        fs.AddDirectory(@"D:\data\folder");
        fs.File.SetAttributes(@"D:\data\folder", FileAttributes.Directory | FileAttributes.ReparsePoint);
        var links = new EntryLinks(fs, path => path == @"D:\data" ? @"\\?\D:\data" : final);

        links.IsLink(@"D:\data\folder").ShouldBe(link);
    }

    [Fact]
    public void IsLink_PlainEntryOrNothing_IsNot()
    {
        var fs = new MockFileSystem();
        fs.AddFile(@"D:\data\file", new MockFileData("x"));
        var links = new EntryLinks(fs, _ => null);

        links.IsLink(@"D:\data\file").ShouldBeFalse();
        links.IsLink(@"D:\data").ShouldBeFalse();
        links.IsLink(@"D:\data\gone").ShouldBeFalse();
    }
}
