using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Insights;
using SessionInsights.Infrastructure.Tests.Common;
using SessionInsights.Infrastructure.Tests.Consent;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Consent.ConsentFixture;

namespace SessionInsights.Infrastructure.Tests.Insights;

/// <summary>A reader that stands in for the readers of #254: one session per day given, and it records what it was asked to read.</summary>
internal sealed class StandInReader(params string[] days) : IPromptHistoryReader
{
    public int Lists { get; private set; }

    public List<string> Read_ { get; } = [];

    public IReadOnlyList<PromptSession> ListSessions()
    {
        Lists++;
        return [.. days.Select(day => new PromptSession("claude", day, PromptStoreFixture.Draft(day: day).SessionStartedAt))];
    }

    public IReadOnlyList<PromptDraft> Read(PromptSession session)
    {
        Read_.Add(session.SessionId);
        return [PromptStoreFixture.Draft("p-" + session.SessionId, session.SessionId) with { SessionId = session.SessionId }];
    }
}

/// <summary>The per-kind delete, its marker and watermarks, the pauses, back-fill and the export (issue #626, Scope 4, 5, 7 and 9).</summary>
public sealed class PromptRecordDeleteTests
{
    private const string Kind_ = InsightsConsentKinds.PromptRecords;
    private const string December = @"prompts\2026-12.jsonl";
    private const string Cleared = @"prompts\cleared.json";
    private const string Marker = "prompts.delete-pending";
    private const string Consents = "consents.json";

    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly PromptStoreFixture f = new();

    public PromptRecordDeleteTests() => SeedConsents();

    private void SeedConsents(string? clearedAt = null)
    {
        var entry = Kind(Kind_, Answer("give", 1, 1));
        if (clearedAt is not null)
        {
            entry = entry[..^1] + $",\"clearedAt\":\"{clearedAt}\"}}";
        }

        f.Fs.AddFile(f.At(Consents), new System.IO.Abstractions.TestingHelpers.MockFileData("{\"schemaVersion\":1,\"kinds\":{" + entry + "}}"));
    }

    private static string Watermark(string at) => $"{{\"clearedAt\":\"{at}\",\"schemaVersion\":1}}";

    private DateTimeOffset? RecordTime => f.Answers.ReadClearedAt(Kind_).At;

    [Fact]
    public async Task Delete_RemovesEveryMonthFile_WritesBothWatermarks_AndKeepsThem()
    {
        await f.Write(PromptStoreFixture.Draft());
        f.Add(@"prompts\2026-11.jsonl", PromptStoreFixture.Row("new", "2026-11-01", 2) + "\n");
        f.Add(@"prompts\2026-10.jsonl", "{\"promptId\":\"cut off");
        f.Add(@"prompts\2026-10.jsonl.tmp", "{\"promptId\":\"half");
        f.Add(@"insights\insights-salt.json", "salt");

        await f.Store.DeleteAsync(Ct);

        f.Fs.AllFiles.ShouldNotContain(p => p.Contains(".jsonl", StringComparison.Ordinal));
        f.Has(Marker).ShouldBeFalse();
        f.Text(Cleared).ShouldContain("2026-12-15T12:00:00");
        RecordTime.ShouldBe(f.Clock.Now);
        f.Has(@"insights\insights-salt.json").ShouldBeTrue();
    }

    [Fact]
    public async Task Delete_WithNothingStored_StillRecordsTheWatermark()
    {
        await f.Store.DeleteAsync(Ct);

        f.Text(Cleared).ShouldContain("2026-12-15");
        RecordTime.ShouldBe(f.Clock.Now);
    }

    [Fact]
    public async Task Backfill_SkipsSessionsBeforeTheWatermark()
    {
        await f.Store.DeleteAsync(Ct);
        f.Clock.Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        var reader = new StandInReader("2026-12-01", "2026-12-18");

        (await f.Store.BackfillAsync(reader, Ct)).ShouldBe(InsightsWriteResult.Written);

        reader.Read_.ShouldBe(["2026-12-18"]);
        f.Text(December).ShouldNotContain("p-2026-12-01");
        f.Text(December).ShouldContain("p-2026-12-18");
    }

    [Fact]
    public async Task Upsert_SessionBeforeTheWatermark_IsNotStored()
    {
        await f.Store.DeleteAsync(Ct);

        await f.Write(PromptStoreFixture.Draft());

        f.Has(December).ShouldBeFalse();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Start_WithAMarker_RepeatsTheDeleteBeforeAnyBackfill(bool watermarkWritten, bool filesGone)
    {
        f.Add(Marker, Watermark("2026-12-10T00:00:00.000Z"));
        if (watermarkWritten)
        {
            f.Add(Cleared, Watermark("2026-12-10T00:00:00.000Z"));
        }

        if (!filesGone)
        {
            f.Add(December, PromptStoreFixture.Row("old", "2026-12-01") + "\n");
        }

        await f.Store.StartAsync(Ct);

        f.Has(December).ShouldBeFalse();
        f.Has(Marker).ShouldBeFalse();
        f.Text(Cleared).ShouldContain("2026-12-10");
        RecordTime.ShouldBe(new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public async Task Backfill_UnreadableMarker_PausesAndReadsNothing()
    {
        f.Add(Marker, "{\"clearedAt\":");
        var reader = new StandInReader("2026-12-01");

        (await f.Store.BackfillAsync(reader, Ct)).ShouldBe(InsightsWriteResult.DeletePending);

        reader.Lists.ShouldBe(0);
    }

    [Fact]
    public async Task Start_ClearedFileMissing_IsRewrittenFromTheRecord()
    {
        SeedConsents("2026-12-10T00:00:00.000Z");

        await f.Store.StartAsync(Ct);
        var reader = new StandInReader("2026-12-01");
        await f.Store.BackfillAsync(reader, Ct);

        f.Text(Cleared).ShouldContain("2026-12-10");
        reader.Read_.ShouldBeEmpty();
    }

    [Fact]
    public async Task Grant_SurvivingClearedFile_IsCarriedIntoTheNewEntry_AndBackfillRuns()
    {
        f.Add(Cleared, Watermark("2026-12-10T00:00:00.000Z"));

        await f.Store.GrantAsync(Ct);
        var reader = new StandInReader("2026-12-01", "2026-12-11");
        var result = await f.Store.BackfillAsync(reader, Ct);

        result.ShouldBe(InsightsWriteResult.Written);
        RecordTime.ShouldBe(new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero));
        reader.Read_.ShouldBe(["2026-12-11"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Backfill_UnreadableWatermarkCopy_PausesAndReAddsNothing(bool inFile)
    {
        if (inFile)
        {
            f.Add(Cleared, "{\"clearedAt\":\"soon\",\"schemaVersion\":1}");
        }
        else
        {
            SeedConsents("soon");
        }

        var reader = new StandInReader("2026-12-01");

        (await f.Store.BackfillAsync(reader, Ct)).ShouldBe(InsightsWriteResult.WatermarkUnreadable);
        (await f.Write(PromptStoreFixture.Draft())).ShouldBe(InsightsWriteResult.WatermarkUnreadable);
        reader.Lists.ShouldBe(0);
        f.Has(December).ShouldBeFalse();

        // The user's delete ends the pause.
        await f.Store.DeleteAsync(Ct);
        (await f.Store.BackfillAsync(reader, Ct)).ShouldBe(InsightsWriteResult.Written);
    }

    [Theory]
    [InlineData(nameof(InsightsWriteResult.NotGiven))]
    [InlineData(nameof(InsightsWriteResult.FolderNotConfirmed))]
    [InlineData(nameof(InsightsWriteResult.NewerVersion))]
    [InlineData(nameof(InsightsWriteResult.UnreadableMonthFile))]
    [InlineData(nameof(InsightsWriteResult.SaltUnavailable))]
    public async Task Backfill_WhilePaused_ReadsNoTranscript(string pause)
    {
        switch (pause)
        {
            case nameof(InsightsWriteResult.NotGiven):
                f.Gate.Given.Clear();
                break;
            case nameof(InsightsWriteResult.FolderNotConfirmed):
                f.Folders.Reading = OwnSessionsFixture.Raised(OwnSessionsFixture.ClaudeOtherOwner());
                break;
            case nameof(InsightsWriteResult.NewerVersion):
                f.Add(December, PromptStoreFixture.Row("n", "2026-12-01", 2) + "\n");
                break;
            case nameof(InsightsWriteResult.UnreadableMonthFile):
                f.Add(December, "{\"promptId\":\"cut off");
                break;
            default:
                f.Salt.Hasher = null;
                break;
        }

        var reader = new StandInReader("2026-12-01");

        (await f.Store.BackfillAsync(reader, Ct)).ToString().ShouldBe(pause);

        reader.Lists.ShouldBe(0);
        reader.Read_.ShouldBeEmpty();
    }

    [Fact]
    public async Task Backfill_FlagConfirmedByAStandIn_Runs_AndTwiceEqualsOnce()
    {
        f.Folders.Reading = OwnSessionsFixture.Raised(OwnSessionsFixture.ClaudeOtherOwner());
        f.Confirmation.Confirmed = true;
        var reader = new StandInReader("2026-12-01");

        await f.Store.BackfillAsync(reader, Ct);
        var once = f.Text(December);
        await f.Store.BackfillAsync(reader, Ct);

        f.Text(December).ShouldBe(once);
    }

    [Theory]
    [InlineData("flag")]
    [InlineData("watermark")]
    [InlineData("salt")]
    [InlineData("month")]
    public async Task EveryPause_LeavesPurgeExportAndDeleteRunning(string pause)
    {
        f.Add(@"prompts\2025-10.jsonl", PromptStoreFixture.Row("expired", "2025-10-01") + "\n");
        f.Add(@"prompts\2026-11.jsonl", PromptStoreFixture.Row("kept", "2026-11-01") + "\n");
        switch (pause)
        {
            case "flag":
                f.Folders.Reading = OwnSessionsFixture.Raised(OwnSessionsFixture.ClaudeOtherOwner());
                break;
            case "watermark":
                f.Add(Cleared, "{\"clearedAt\":\"soon\"}");
                break;
            case "salt":
                f.Salt.Hasher = null;
                break;
            default:
                f.Add(December, "{\"promptId\":\"cut off");
                break;
        }

        await f.Purge();
        var export = await f.Store.ExportAsync(Ct);

        f.Has(@"prompts\2025-10.jsonl").ShouldBeFalse();
        export.Rows.Select(r => r.PromptId).ShouldBe(["kept"]);

        await f.Store.DeleteAsync(Ct);
        f.Has(@"prompts\2026-11.jsonl").ShouldBeFalse();
    }

    [Fact]
    public async Task Read_GivesTheRowsOfTheSourceAndDays_OnceEach()
    {
        var row = PromptStoreFixture.Row("twice", "2026-12-01") + "\n";
        f.Add(December, row);
        f.Add(@"prompts\2026-11.jsonl", row + PromptStoreFixture.Row("earlier", "2026-11-02") + "\n");

        var read = await f.Store.ReadAsync("claude", new(new(2026, 12, 1), new(2026, 12, 31)), Ct);

        read.Rows.Select(r => r.PromptId).ShouldBe(["twice"]);
        (await f.Store.ReadAsync("copilot", new(new(2026, 1, 1), new(2026, 12, 31)), Ct)).Rows.ShouldBeEmpty();
    }

    [Fact]
    public async Task Export_HoldsTheFieldsTheAnswersAndTheFilesItCouldNotRead_AndNoSalt()
    {
        await f.Write(PromptStoreFixture.Draft());
        f.Add(@"prompts\2026-11.jsonl", PromptStoreFixture.Row("newer", "2026-11-01", 2) + "\n");
        f.Add(@"insights\insights-salt.json", "{\"saltId\":\"salt-1\",\"salt\":\"c2VjcmV0\",\"schemaVersion\":1}");

        var export = await f.Store.BuildExportAsync(Ct);

        var text = export.ToJsonString();
        export["rows"]!.AsArray().Count.ShouldBe(1);
        export["rows"]![0]!["saltId"]!.GetValue<string>().ShouldBe("salt-1");
        export["consent"]!["answers"]!.AsArray().Count.ShouldBe(1);
        export["unreadableFiles"]![0]!["name"]!.GetValue<string>().ShouldBe("2026-11.jsonl");
        export["unreadableFiles"]![0]!["text"]!.GetValue<string>().ShouldContain("newer");
        text.ShouldNotContain("c2VjcmV0");
    }

    [Fact]
    public async Task StartNewSalt_OnlyWhileGiven()
    {
        f.Salt.Hasher = null;

        (await f.Store.StartNewSaltAsync(Ct)).ShouldBeTrue();

        f.Gate.Given.Clear();
        (await f.Store.StartNewSaltAsync(Ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task Grant_UnreadableSalt_IsNotReplaced()
    {
        var real = new PromptStoreFixture(realSalt: true);
        real.Add(@"insights\insights-salt.json", "damaged");

        await real.Store.GrantAsync(Ct);
        await real.Store.StartAsync(Ct);
        (await real.Write(PromptStoreFixture.Draft())).ShouldBe(InsightsWriteResult.SaltUnavailable);

        real.Text(@"insights\insights-salt.json").ShouldBe("damaged");
    }

    [Fact]
    public async Task Uninstall_AfterTheRealStoreWrote_LeavesNothingOfTheStore()
    {
        var uninstall = new OwnDataRemovalFixture(PromptStoreFixture.Root);
        var real = new PromptStoreFixture(uninstall.Fs, realSalt: true);
        real.Add(Consents, "{\"schemaVersion\":1,\"kinds\":{" + Kind(Kind_, Answer("give", 1, 1)) + "}}");
        await real.Store.GrantAsync(Ct);
        await real.Write(PromptStoreFixture.Draft("a", "2026-11-01"));
        await real.Store.DeleteAsync(Ct);
        real.Clock.Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        await real.Write(PromptStoreFixture.Draft("b", "2026-12-18"));
        real.Has(December).ShouldBeTrue();

        var result = uninstall.Run();

        result.Left.ShouldBeEmpty();
        uninstall.Files().ShouldBeEmpty();
    }

    [Fact]
    public async Task Stored_BytesHoldNoProjectPath()
    {
        await f.Write(PromptStoreFixture.Draft() with { ProjectKey = @"C:\MARKER-PATH\branch-MARKER" });
        await f.Store.DeleteAsync(Ct);
        f.Clock.Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        await f.Write(PromptStoreFixture.Draft(day: "2026-12-18") with { ProjectKey = @"C:\MARKER-PATH\branch-MARKER" });

        var stored = f.Fs.Directory.GetFiles(f.At("prompts"));
        stored.ShouldNotBeEmpty();
        stored.ShouldAllBe(path => !f.Fs.File.ReadAllText(path).Contains("MARKER", StringComparison.OrdinalIgnoreCase));
    }
}
