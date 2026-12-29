using System;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Insights;
using SessionInsights.Infrastructure.Insights;
using SessionInsights.Infrastructure.Tests.Common;
using SessionInsights.Infrastructure.Tests.Snapshots;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Consent.ConsentFixture;

namespace SessionInsights.Infrastructure.Tests.Insights;

/// <summary>The findings on the per-prompt record store that issue #866 closes. Made-up data only.</summary>
public sealed class PromptRecordFindingsTests
{
    private const string Kind_ = InsightsConsentKinds.PromptRecords;
    private const string Expired = @"prompts\2025-10.jsonl";
    private const string December = @"prompts\2026-12.jsonl";
    private const string Cleared = @"prompts\cleared.json";
    private const string Marker = "prompts.delete-pending";
    private const string Consents = "consents.json";
    private const string Salt = @"insights\insights-salt.json";
    private const string Theirs = "made-up content of somebody else";

    private static readonly CancellationToken Ct = CancellationToken.None;

    private static void Seed(PromptStoreFixture f, params string[] answers) =>
        f.Add(Consents, "{\"schemaVersion\":1,\"kinds\":{" + Kind(Kind_, answers) + "}}");

    private static PromptStoreFixture Given(PromptStoreFixture? fixture = null)
    {
        var f = fixture ?? new PromptStoreFixture();
        Seed(f, Answer("give", 1, 1));
        return f;
    }

    private static string Watermark(string at) => $"{{\"clearedAt\":\"{at}\",\"schemaVersion\":1}}";

    [Theory]
    [InlineData("0000-01", false)]
    [InlineData("9999-12", true)]
    public async Task Purge_MonthNameOutOfRange_PurgesTheOtherMonthFiles(string name, bool stays)
    {
        var f = Given();
        f.Add($@"prompts\{name}.jsonl", PromptStoreFixture.Row("odd", "2026-12-01") + "\n");
        f.Add(Expired, PromptStoreFixture.Row("expired", "2025-10-01") + "\n");
        f.Add(December, PromptStoreFixture.Row("kept", "2026-12-01") + "\n");

        await f.Purge();

        f.Has(Expired).ShouldBeFalse();
        f.Has(December).ShouldBeTrue();
        // A month of the year 0 is long past; a month far ahead is not.
        f.Has($@"prompts\{name}.jsonl").ShouldBe(stays);
    }

    [Theory]
    [InlineData("0000-01")]
    [InlineData("9999-12")]
    public async Task ReadWriteExportAndDelete_MonthNameOutOfRange_DoNotThrow(string name)
    {
        var f = Given();
        f.Add($@"prompts\{name}.jsonl", PromptStoreFixture.Row("odd", "2026-12-01") + "\n");

        (await f.Write(PromptStoreFixture.Draft())).ShouldBe(InsightsWriteResult.Written);
        var read = await f.Store.ReadAsync("claude", new(new(2026, 12, 1), new(2026, 12, 31)), Ct);
        var export = await f.Store.BuildExportAsync(Ct);

        read.Rows.Select(r => r.PromptId).ShouldBe(["odd", "p1"], ignoreOrder: true);
        export["rows"]!.AsArray().Count.ShouldBe(2);

        await f.Store.DeleteAsync(Ct);

        f.Has($@"prompts\{name}.jsonl").ShouldBeFalse();
    }

    [Theory]
    [InlineData("prompts")]
    [InlineData("insights")]
    public async Task Write_AFileUnderAFolderName_IsRenamedAside_AndTheWriteWorks(string name)
    {
        var f = Given(new PromptStoreFixture(realSalt: true));
        f.Add(name, Theirs);

        (await f.Write(PromptStoreFixture.Draft())).ShouldBe(InsightsWriteResult.Written);

        f.Has(December).ShouldBeTrue();
        f.Text(name + ".not-from-session-insights").ShouldBe(Theirs);
    }

    [Theory]
    [InlineData("prompts")]
    [InlineData("insights")]
    public async Task Delete_AFileUnderAFolderName_Works_AndKeepsTheFile(string name)
    {
        var f = Given(new PromptStoreFixture(realSalt: true));
        f.Add(name, Theirs);

        await f.Store.DeleteAsync(Ct);

        f.Has(Marker).ShouldBeFalse();
        f.Text(Cleared).ShouldContain("2026-12-15");
        var kept = name == "prompts" ? name + ".not-from-session-insights" : name;
        f.Text(kept).ShouldBe(Theirs);
    }

    [Theory]
    [InlineData("prompts")]
    [InlineData("insights")]
    public async Task Grant_AFileUnderAFolderName_LeavesTheWriteWorking(string name)
    {
        var f = Given(new PromptStoreFixture(realSalt: true));
        f.Add(name, Theirs);

        await f.Store.GrantAsync(Ct);

        (await f.Write(PromptStoreFixture.Draft())).ShouldBe(InsightsWriteResult.Written);
        f.Text(name + ".not-from-session-insights").ShouldBe(Theirs);
    }

    [Fact]
    public async Task Write_AFileThatCannotBeRenamed_StaysAndBlocks()
    {
        var f = Given(new PromptStoreFixture(wrap: mock => new HookedFileSystem(
            mock,
            new HookedFile(mock) { BeforeMove = (from, _) => ThrowFor(from, "prompts") },
            mock.Directory)));
        f.Add("prompts", Theirs);

        await Should.ThrowAsync<IOException>(() => f.Write(PromptStoreFixture.Draft()));

        f.Text("prompts").ShouldBe(Theirs);
    }

    private static void ThrowFor(string path, string name)
    {
        if (path.EndsWith(name, StringComparison.Ordinal))
        {
            throw new IOException("made-up lock");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Delete_NewTextPendingOrDeclined_RecordsTheTime_AndBackfillBringsNothingBack(bool declined)
    {
        var f = new PromptStoreFixture();
        Seed(f, declined ? [Answer("give", 1, 1), Answer("decline", 2, 2)] : [Answer("give", 1, 1)]);
        f.Gate.Given.Clear();

        await f.Store.DeleteAsync(Ct);

        f.Answers.ReadClearedAt(Kind_).At.ShouldBe(f.Clock.Now);
        f.Text(Cleared).ShouldContain("2026-12-15T12:00:00");

        // The new text is accepted later.
        f.Gate.Given.Add(Kind_);
        f.Clock.Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        await f.Store.GrantAsync(Ct);
        var reader = new StandInReader("2026-12-01", "2026-12-18");
        (await f.Store.BackfillAsync(reader, Ct)).ShouldBe(InsightsWriteResult.Written);

        reader.Read_.ShouldBe(["2026-12-18"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Delete_NoAnswerForTheKind_CreatesNothing(bool onlyDeclined)
    {
        var f = new PromptStoreFixture();
        f.Gate.Given.Clear();
        if (onlyDeclined)
        {
            Seed(f, Answer("decline", 1, 1));
        }

        await f.Store.DeleteAsync(Ct);

        f.Fs.AllFiles.ShouldBe(onlyDeclined ? [f.At(Consents)] : []);
        f.Fs.Directory.Exists(f.At("prompts")).ShouldBeFalse();
    }

    private const string Aside = "consents.unreadable-20261214T000000Z.json";

    private static PromptStoreFixture Unreadable(string record, out string original)
    {
        var f = new PromptStoreFixture();
        Seed(f, Answer("give", 1, 1));
        original = f.Text(Consents);
        f.Add(Consents, record);
        f.Gate.Given.Clear();
        return f;
    }

    /// <summary>The original record is back: back-fill reads only what came after the delete.</summary>
    private static async Task ReadsAgain_AndBackfillBringsNothingBack(PromptStoreFixture f, string original, DateTimeOffset deletedAt)
    {
        f.Add(Consents, original);
        f.Gate.Given.Add(Kind_);
        f.Clock.Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        await f.Store.StartAsync(Ct);
        var reader = new StandInReader("2026-12-01", "2026-12-18");

        (await f.Store.BackfillAsync(reader, Ct)).ShouldBe(InsightsWriteResult.Written);

        reader.Read_.ShouldBe(["2026-12-18"]);
        f.Answers.ReadClearedAt(Kind_).At.ShouldBe(deletedAt);
    }

    [Theory]
    [InlineData("cut off")]
    [InlineData("{\"schemaVersion\":2,\"kinds\":{}}")]
    public async Task Delete_ConsentRecordUnreadable_NoFolder_RecordsTheTime_AndBackfillBringsNothingBack(string record)
    {
        var f = Unreadable(record, out var original);

        await f.Store.DeleteAsync(Ct);

        f.Text(Cleared).ShouldContain("2026-12-15T12:00:00");
        f.Has(Marker).ShouldBeFalse();
        f.Text(Consents).ShouldBe(record);
        f.Record.AsideFiles().ShouldBeEmpty();
        await ReadsAgain_AndBackfillBringsNothingBack(f, original, new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public async Task Delete_ConsentRecordUnreadable_NoCopyCanBeStored_KeepsTheMarker_AndFails()
    {
        var f = Unreadable("cut off", out var original);
        f.Access.Succeeds = false;

        await Should.ThrowAsync<IOException>(() => f.Store.DeleteAsync(Ct));
        f.Has(Marker).ShouldBeTrue();

        // The next start repeats it, still without an answer, with the time of the first try.
        f.Access.Succeeds = true;
        f.Clock.Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
        await f.Store.StartAsync(Ct);

        f.Text(Cleared).ShouldContain("2026-12-15T12:00:00");
        f.Has(Marker).ShouldBeFalse();
        await ReadsAgain_AndBackfillBringsNothingBack(f, original, new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public async Task Delete_ARecordInUseAtAnyRead_StillRecordsTheTime()
    {
        var runsWithAFailingRead = 0;
        for (var first = 1; ; first++)
        {
            HookedFile file = null!;
            var f = new PromptStoreFixture(wrap: mock => new HookedFileSystem(mock, file = new HookedFile(mock), mock.Directory), hookRecord: true);
            // Consented, and a new text is pending.
            Seed(f, Answer("give", 1, 1));
            f.Gate.Given.Clear();
            var reads = 0;
            var failed = 0;
            file.BeforeReadAllText = path =>
            {
                // Two in a row: the record is read a second time after a failure.
                if (path.EndsWith(Consents, StringComparison.Ordinal) && (++reads == first || reads == first + 1))
                {
                    failed++;
                    throw new IOException("in use", unchecked((int)0x80070020));
                }
            };

            await f.Store.DeleteAsync(Ct);

            f.Text(Cleared).ShouldContain("2026-12-15T12:00:00", Case.Sensitive, $"the reads from number {first} failed");
            if (failed == 0)
            {
                break;
            }

            runsWithAFailingRead++;
        }

        // Without this the test passes when the hook is not wired.
        runsWithAFailingRead.ShouldBeGreaterThan(0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Delete_ARecordWithoutAnAnswerForTheKind_RecordsTheTimeOnlyWithACopyRenamedAside(bool renamedAside)
    {
        var f = new PromptStoreFixture();
        f.Add(Consents, "{\"schemaVersion\":1,\"kinds\":{" + Kind("usage-history", Answer("give", 1, 1)) + "}}");
        f.Gate.Given.Clear();
        if (renamedAside)
        {
            f.Add(Aside, "cut off");
        }

        var before = f.Fs.AllFiles.ToDictionary(path => path, path => f.Fs.File.ReadAllText(path));

        await f.Store.DeleteAsync(Ct);

        if (renamedAside)
        {
            f.Text(Cleared).ShouldContain("2026-12-15T12:00:00");
            f.Answers.ReadClearedAt(Kind_).At.ShouldBe(f.Clock.Now);
            f.Record.Load().Answers(Kind_).ShouldBeEmpty();
        }
        else
        {
            f.Fs.AllFiles.ToDictionary(path => path, path => f.Fs.File.ReadAllText(path)).ShouldBe(before, ignoreOrder: true);
            f.Fs.Directory.Exists(f.At("prompts")).ShouldBeFalse();
        }
    }

    [Fact]
    public async Task Delete_NeitherWatermarkCopyCanBeStored_KeepsTheMarker_AndFails()
    {
        // No consent record to hold the time, and no folder to hold it.
        var f = new PromptStoreFixture();
        f.Access.Succeeds = false;

        await Should.ThrowAsync<IOException>(() => f.Store.DeleteAsync(Ct));

        f.Has(Marker).ShouldBeTrue();
    }

    [Theory]
    [InlineData(Marker)]
    [InlineData(Cleared)]
    public async Task Delete_KeepsALaterTimeThatIsAlreadyHeld(string holder)
    {
        var f = Given();
        f.Add(holder, Watermark("2027-01-01T00:00:00.000Z"));

        await f.Store.DeleteAsync(Ct);

        f.Text(Cleared).ShouldContain("2027-01-01T00:00:00");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WriteAndBackfill_AWatermarkCopyCannotBeRewritten_Pause(bool recordCannot)
    {
        var f = new PromptStoreFixture();
        if (recordCannot)
        {
            // The file holds a time and there is no record to write it to.
            f.Add(Cleared, Watermark("2026-12-10T00:00:00.000Z"));
        }
        else
        {
            // The record holds a time and the folder of the file cannot be restricted.
            Seed(f, Answer("give", 1, 1));
            (await f.Answers.SetClearedAtAsync(Kind_, new(2026, 12, 10, 0, 0, 0, TimeSpan.Zero), Ct)).ShouldBeTrue();
            f.Fs.Directory.CreateDirectory(f.At("prompts"));
            f.Access.Succeeds = false;
        }

        var reader = new StandInReader("2026-12-11");

        (await f.Write(PromptStoreFixture.Draft(day: "2026-12-11"))).ShouldBe(InsightsWriteResult.WatermarkUnreadable);
        (await f.Store.BackfillAsync(reader, Ct)).ShouldBe(InsightsWriteResult.WatermarkUnreadable);

        reader.Lists.ShouldBe(0);
        f.Has(December).ShouldBeFalse();
    }

    [Fact]
    public async Task Delete_KeepsAMonthFileThatIsSomebodyElses()
    {
        var f = Given();
        const string foreign = @"prompts\2026-10.jsonl";
        f.Add(foreign, "{\"recipe\":1}\n");
        f.Add(December, PromptStoreFixture.Row("own", "2026-12-01") + "\n");

        await f.Store.DeleteAsync(Ct);

        f.Has(December).ShouldBeFalse();
        f.Text(foreign).ShouldBe("{\"recipe\":1}\n");
    }
}
