using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Consent;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>One place where a sentinel was found: a file (relative path with <c>/</c>, or its name), or a log entry.</summary>
internal sealed record ScanHit(string Place, string Sentinel);

/// <summary>
/// Looks for sentinels in the content and the relative names of every file under a root, and in the template, message, property values
/// and exception text of every log entry. The exception text is included on purpose: <c>ListLogger.AllText()</c> does not read it, and a
/// logged exception is where a file path would travel.
/// </summary>
internal static class NeverStoredScan
{
    public static List<ScanHit> Find(IFileSystem fs, string root, IEnumerable<IReadOnlyList<LogEntry>> logs, IEnumerable<string> sentinels)
    {
        var wanted = sentinels.ToList();
        var hits = new List<ScanHit>();
        if (fs.Directory.Exists(root))
        {
            foreach (var file in fs.Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                var place = fs.Path.GetRelativePath(root, file).Replace('\\', '/');
                hits.AddRange(FindInText(place, place, wanted));
                hits.AddRange(FindInText(place, fs.File.ReadAllText(file), wanted));
            }
        }

        foreach (var entry in logs.SelectMany(l => l))
        {
            var texts = new[] { entry.Template, entry.Message }
                .Concat(entry.Properties.Values.Select(value => value?.ToString() ?? string.Empty))
                .Append(entry.Exception?.ToString() ?? string.Empty);
            hits.AddRange(FindInText("log: " + entry.Level, string.Join('\n', texts), wanted));
        }

        return hits;
    }

    /// <summary>Each sentinel found in the text, once per call (a place that holds a sentinel twice is one hit). The match ignores case.</summary>
    public static List<ScanHit> FindInText(string place, string text, IEnumerable<string> sentinels) =>
        [.. sentinels.Where(sentinel => text.Contains(sentinel, StringComparison.OrdinalIgnoreCase)).Select(sentinel => new ScanHit(place, sentinel))];
}

/// <summary>
/// The never-stored scan of #553 (ADR-0008 "Never stored", ADR-0021 decision 8): the real readers, pass, store and consent layer over
/// transcripts that hold every sentinel, then every file under the data root and every captured log is scanned, and so is the export.
/// </summary>
public sealed class NeverStoredScanTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    public static TheoryData<bool, bool, SessionSource> Rows => new()
    {
        { true, false, SessionSource.Claude },
        { false, false, SessionSource.Claude },
        { true, true, SessionSource.Claude },
        { true, false, SessionSource.Copilot },
        { false, false, SessionSource.Copilot },
        { true, true, SessionSource.Copilot },
    };

    private static bool IsUnder(string place, string folder) => place.StartsWith(folder, StringComparison.Ordinal);

    [Theory]
    [MemberData(nameof(Rows))]
    public async Task StoredFiles_SentinelFixture_NoPromptPathOrToolInputOnDisk(bool names, bool failingRead, SessionSource source)
    {
        var s = new SentinelScenario(names, failingRead, source);
        foreach (var sentinel in s.Planted)
        {
            s.TranscriptText.ShouldContain(sentinel, Case.Sensitive);
        }

        s.ParsedCwd().ShouldNotBeNull().ShouldContain(Sentinels.Project, Case.Sensitive);
        s.DataRoot.ShouldContain(Sentinels.User, Case.Sensitive);
        s.ClaudeRoot.ShouldContain(Sentinels.User, Case.Sensitive);
        s.CopilotRoot.ShouldContain(Sentinels.User, Case.Sensitive);
        if (source == SessionSource.Copilot)
        {
            // The title is the name of workspace.yaml, else its summary; both are under 120 characters, so they arrive untruncated.
            s.Parsed(s.Id).ShouldNotBeNull().Title.ShouldBe(Sentinels.Title);
            s.Parsed(s.SecondId).ShouldNotBeNull().Title.ShouldBe(Sentinels.Summary);
        }

        await s.RunAsync();

        s.Fx.Rows.Stored("2026-12").ShouldNotBeEmpty("the pass wrote rows");
        s.Fx.Fs.Directory.GetFiles(s.Fx.Folder, "2026-12.jsonl").ShouldHaveSingleItem();
        if (failingRead)
        {
            s.ReaderEntries.Where(e => e.Level == LogLevel.Warning && e.Message.Contains(s.LockedId, StringComparison.Ordinal)).ShouldHaveSingleItem();
        }
        else
        {
            s.ReaderEntries.ShouldNotContain(e => e.Level == LogLevel.Warning);
        }

        var hits = NeverStoredScan.Find(s.Fx.Fs, s.DataRoot, s.Logs, Sentinels.All);

        hits.Where(h => Sentinels.NeverStored.Contains(h.Sentinel)).ShouldBeEmpty("a never-stored value is in a stored file name, a stored file or a log");
        var nameHits = hits.Where(h => Sentinels.Names.Contains(h.Sentinel)).ToList();
        if (names)
        {
            nameHits.ShouldNotBeEmpty("with agent-names given, the name rows hold the names");
            nameHits.ShouldAllBe(h => IsUnder(h.Place, "snapshots/names/"), "a name sentinel is stored only in the name files");
            nameHits.Select(h => h.Sentinel).Distinct().Order().ShouldBe(Sentinels.Names.Order(), "both names are stored");
        }
        else
        {
            nameHits.ShouldBeEmpty("with agent-names not given, no name is stored or logged");
        }
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public async Task Export_SentinelFixture_NothingFromNeverStoredList(bool names, bool failingRead, SessionSource source)
    {
        var s = new SentinelScenario(names, failingRead, source);
        await s.RunAsync();
        s.Fx.Rows.Stored("2026-12").ShouldNotBeEmpty("the pass wrote rows");
        await s.PlantAsideFileAsync();
        s.Fx.AsideFiles().ShouldHaveSingleItem();

        var export = await s.Fx.NewExport().BuildAsync(Ct);

        var text = export.ToJsonString();
        var nameRows = ((JsonArray)export["nameRows"]!).ToJsonString();
        ((JsonArray)export["asideConsentFiles"]!).Count.ShouldBe(1);
        NeverStoredScan.FindInText("export", text, Sentinels.NeverStored).ShouldBeEmpty("a never-stored value is in the export");
        NeverStoredScan.FindInText("export", text, [s.DataRoot, s.DataRoot.Replace("\\", "\\\\"), s.ClaudeRoot, s.ClaudeRoot.Replace("\\", "\\\\")])
            .ShouldBeEmpty("a path of the data or transcript root is in the export");
        var copy = (JsonObject)export.DeepClone();
        copy.Remove("nameRows");
        NeverStoredScan.FindInText("export", copy.ToJsonString(), Sentinels.Names).ShouldBeEmpty("a name is outside nameRows");
        if (names)
        {
            NeverStoredScan.FindInText("nameRows", nameRows, Sentinels.Names).Select(h => h.Sentinel).Distinct().Order()
                .ShouldBe(Sentinels.Names.Order(), "with agent-names given, nameRows holds both names");
        }
        else
        {
            ((JsonArray)export["nameRows"]!).ShouldBeEmpty("agent-names was never given");
        }
    }

    [Theory]
    [InlineData("file")]
    [InlineData("file name")]
    [InlineData("log line")]
    [InlineData("log exception")]
    public void SentinelScan_FindsAPlantedSentinel(string where)
    {
        var fs = new System.IO.Abstractions.TestingHelpers.MockFileSystem();
        const string root = @"C:\data\control";
        fs.Directory.CreateDirectory(fs.Path.Combine(root, "snapshots"));
        fs.File.WriteAllText(fs.Path.Combine(root, "snapshots", "clean.jsonl"), "nothing to find");
        var logger = new ListLogger<NeverStoredScanTests>();
        logger.LogInformation("nothing to find");
        switch (where)
        {
            case "file":
                fs.File.WriteAllText(fs.Path.Combine(root, "snapshots", "planted.jsonl"), "before " + Sentinels.Prompt + " after");
                break;
            case "file name":
                fs.File.WriteAllText(fs.Path.Combine(root, "snapshots", Sentinels.Project + ".jsonl"), "nothing to find");
                break;
            case "log line":
                logger.LogInformation("planted {Value}", Sentinels.ToolOutput);
                break;
            default:
                logger.LogWarning(new IOException("The process cannot access " + Sentinels.User), "Could not read a session");
                break;
        }

        var hits = NeverStoredScan.Find(fs, root, [logger.Entries], Sentinels.All);

        var hit = hits.ShouldHaveSingleItem();
        hit.Sentinel.ShouldBe(where switch
        {
            "file" => Sentinels.Prompt,
            "file name" => Sentinels.Project,
            "log line" => Sentinels.ToolOutput,
            _ => Sentinels.User,
        });
        hit.Place.ShouldStartWith(where.StartsWith("log", StringComparison.Ordinal) ? "log" : "snapshots/");
    }
}
