using System;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Insights;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Insights.WithdrawalFixture;

namespace SessionInsights.Infrastructure.Tests.Insights;

public sealed class PromptRecordWithdrawPendingTests
{
    private readonly WithdrawalFixture w = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("start")]
    [InlineData("daily")]
    [InlineData("grant")]
    public async Task Pending_WithALaterGive_IsClosedUntilALaterRunCompletesIt(string completedBy)
    {
        await w.GiveAndStoreAsync();
        w.Answer(ConsentAction.Withdraw, 2);
        w.FailDeleteOf("2026-12.jsonl");
        await Should.ThrowAsync<IOException>(w.Withdraw);
        w.Answer(ConsentAction.Give, 3);
        await w.F.Store.GrantAsync(Ct);
        var reader = new StandInReader("2026-12-01");

        var read = await w.F.Store.ReadAsync("claude", new InsightsDayRange(DateOnly.MinValue, DateOnly.MaxValue), Ct);
        read.Refusal.ShouldBe(InsightsRefusal.WithdrawPending);
        var export = await w.F.Store.ExportAsync(Ct);
        export.Refusal.ShouldBe(InsightsRefusal.WithdrawPending);
        var document = await w.F.Store.BuildExportAsync(Ct);
        ((bool?)document["deletionPending"]).ShouldBe(true);
        document["rows"]!.AsArray().Count.ShouldBe(0);
        document["unreadableFiles"]!.AsArray().Count.ShouldBe(0);
        document["consent"].ShouldNotBeNull();
        (await w.F.Write(PromptStoreFixture.Draft("new"))).ShouldBe(InsightsWriteResult.WithdrawPending);
        (await w.F.Store.BackfillAsync(reader, Ct)).ShouldBe(InsightsWriteResult.WithdrawPending);
        reader.Lists.ShouldBe(0);
        (await w.F.Store.StartNewSaltAsync(Ct)).ShouldBeFalse();
        w.F.Text(December).ShouldNotContain("\"new\"");

        w.Free();
        await (completedBy switch
        {
            "start" => w.F.Store.StartAsync(Ct),
            "daily" => w.F.Store.DailyAsync(Ct),
            _ => w.F.Store.GrantAsync(Ct),
        });

        w.F.Has(December).ShouldBeFalse();
        w.DoneText.ShouldBe(DoneFor(2));
        (await w.F.Store.BackfillAsync(reader, Ct)).ShouldBe(InsightsWriteResult.Written);
        reader.Lists.ShouldBe(1);
        (await w.F.Store.ExportAsync(Ct)).Rows.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData("before the record")]
    [InlineData("in its temp file")]
    public async Task Pending_ACrashBeforeTheRecordIsInPlace_IsRepeated(string crash)
    {
        await w.GiveAndStoreAsync();
        w.F.Add(Done, DoneFor(0));
        w.Answer(ConsentAction.Withdraw, 2);
        w.File.BeforeMove = (source, _) =>
        {
            if (source.EndsWith(Done + ".tmp", StringComparison.Ordinal))
            {
                throw new Crash();
            }
        };
        await Should.ThrowAsync<Crash>(w.Withdraw);
        w.DoneText.ShouldBe(DoneFor(0));
        if (crash == "in its temp file")
        {
            w.F.Fs.File.WriteAllText(w.F.At(Done + ".tmp"), "{\"withd");
        }

        w.Free();
        await w.F.Store.StartAsync(Ct);

        w.DoneText.ShouldBe(DoneFor(2));
        w.F.Has(Done + ".tmp").ShouldBeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pending_ALostRecordAfterAGiveAndADelete_KeepsTheLaterTimeOnlyWhileAGiveStands(bool giveStands)
    {
        await GiveWithdrawGiveAndDeleteAsync();
        if (!giveStands)
        {
            w.Answer(ConsentAction.Withdraw, 4);
        }

        w.F.Fs.File.Delete(w.F.At(Done));
        await w.F.Store.StartAsync(Ct);

        w.F.Has(Cleared).ShouldBe(giveStands);
        (w.ClearedInRecord == ConsentTimeState.Ok).ShouldBe(giveStands);
        if (giveStands)
        {
            var reader = new StandInReader("2026-12-01", "2026-12-10");
            (await w.F.Store.BackfillAsync(reader, Ct)).ShouldBe(InsightsWriteResult.Written);
            reader.Read_.ShouldBeEmpty();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pending_ADamagedWatermarkCopy_Goes(bool giveStands)
    {
        await w.GiveAndStoreAsync();
        w.Answer(ConsentAction.Withdraw, 2);
        if (giveStands)
        {
            w.Answer(ConsentAction.Give, 3);
        }

        w.F.Add(Cleared, "cut off");

        await w.F.Store.StartAsync(Ct);

        w.F.Has(Cleared).ShouldBeFalse();
        w.DoneText.ShouldBe(DoneFor(2));
    }

    [Fact]
    public async Task Pending_ADeleteThatStoppedAfterItsMarker_MovesItsTimeToBothCopiesFirst()
    {
        await GiveWithdrawGiveAndMarkerAsync();

        await w.F.Store.StartAsync(Ct);

        w.F.Has(Marker).ShouldBeFalse();
        w.F.Has(December).ShouldBeFalse();
        w.F.Text(Cleared).ShouldBe(Watermark("2026-12-12T00:00:00.000Z"));
        w.ClearedAtInRecord.ShouldBe(new DateTimeOffset(2026, 12, 12, 0, 0, 0, TimeSpan.Zero));
        var reader = new StandInReader("2026-12-01", "2026-12-10");
        await w.F.Store.BackfillAsync(reader, Ct);
        reader.Read_.ShouldBeEmpty();
    }

    [Fact]
    public async Task Pending_NoCopyCanHoldTheMarkerTime_KeepsTheMarkerAndStaysPending()
    {
        await GiveWithdrawGiveAndMarkerAsync();
        // The consent record is written past the hooks: a read-only file under the name of its temp file makes that write fail.
        w.F.Fs.AddFile(w.F.At("consents.json.tmp"), new MockFileData("x") { Attributes = FileAttributes.ReadOnly });
        w.File.BeforeMove = (_, destination) =>
        {
            if (destination.EndsWith("cleared.json", StringComparison.Ordinal))
            {
                throw new IOException("held");
            }
        };

        await w.F.Store.StartAsync(Ct);

        w.F.Has(December).ShouldBeFalse();
        w.F.Has(Marker).ShouldBeTrue();
        w.DoneText.ShouldBeNull();
        (await w.F.Store.ExportAsync(Ct)).Refusal.ShouldBe(InsightsRefusal.WithdrawPending);
    }

    [Theory]
    [InlineData(Done, 1)]
    [InlineData(Done, 2)]
    [InlineData("prompts.delete-pending", 1)]
    [InlineData(@"prompts\cleared.json", 1)]
    [InlineData(Done, null)]
    [InlineData("prompts.delete-pending", null)]
    [InlineData(@"prompts\cleared.json", null)]
    public async Task Pending_AFileInUseWhileAGiveStands_DeletesNothingUntilItCanBeRead(string file, int? onlyRead)
    {
        await GiveWithdrawGiveAndMarkerAsync();
        w.F.Add(Done, DoneFor(0));
        w.F.Add(Cleared, Watermark("2026-12-12T00:00:00.000Z"));
        w.InUse(file, onlyRead);

        await w.F.Store.StartAsync(Ct);

        if (onlyRead is null)
        {
            w.F.Has(December).ShouldBeTrue();
            w.F.Has(Marker).ShouldBeTrue();
            w.F.Has(Cleared).ShouldBeTrue();
            (await w.F.Write(PromptStoreFixture.Draft("new"))).ShouldNotBe(InsightsWriteResult.Written);
        }

        // Whatever was read, the time of the delete is never lost: it is in the marker or in a copy.
        (w.F.Has(Marker) || w.ClearedAtInRecord == new DateTimeOffset(2026, 12, 12, 0, 0, 0, TimeSpan.Zero)).ShouldBeTrue();

        w.Free();
        await w.F.Store.StartAsync(Ct);
        w.F.Has(December).ShouldBeFalse();
        w.F.Has(Marker).ShouldBeFalse();
        w.ClearedAtInRecord.ShouldBe(new DateTimeOffset(2026, 12, 12, 0, 0, 0, TimeSpan.Zero));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(null)]
    public async Task Completed_TheRecordInUse_DeletesNothingUnderTheNewConsent(int? onlyRead)
    {
        await GiveWithdrawAndGiveAsync();
        await w.F.Store.GrantAsync(Ct);
        (await w.F.Write(PromptStoreFixture.Draft("new"))).ShouldBe(InsightsWriteResult.Written);
        w.InUse(Done, onlyRead);

        await w.F.Store.StartAsync(Ct);
        await w.F.Store.GrantAsync(Ct);
        await w.F.Store.DailyAsync(Ct);

        w.Free();
        w.F.Text(December).ShouldContain("\"new\"");
    }

    [Theory]
    [InlineData("prompts.delete-pending")]
    [InlineData(@"prompts\cleared.json")]
    public async Task Pending_AFileInUseWithoutAGive_DeletesTheRowsAnyway(string file)
    {
        await w.GiveAndStoreAsync();
        w.F.Add(Marker, Watermark("2026-12-12T00:00:00.000Z"));
        w.F.Add(Cleared, Watermark("2026-12-12T00:00:00.000Z"));
        w.Answer(ConsentAction.Withdraw, 2);
        w.InUse(file);

        await w.Withdraw();

        w.Free();
        w.ShouldHoldNothingOfTheKind();
    }

    [Theory]
    [InlineData("month file")]
    [InlineData("copy file")]
    [InlineData("copy in the consent record")]
    [InlineData("marker")]
    [InlineData("damaged marker")]
    public async Task Start_AfterACompletedWithdrawal_RemovesWhatIsLeft(string left)
    {
        await w.GiveAndStoreAsync();
        w.Answer(ConsentAction.Withdraw, 2);
        await w.Withdraw();
        w.DoneText.ShouldBe(DoneFor(2));
        switch (left)
        {
            case "month file":
                w.F.Add(December, PromptStoreFixture.Row("a", "2026-12-01"));
                break;
            case "copy file":
                w.F.Add(Cleared, Watermark(Time(30)));
                break;
            case "copy in the consent record":
                (await w.F.Answers.SetClearedAtAsync(InsightsConsentKinds.PromptRecords, w.F.Clock.Now, Ct)).ShouldBeTrue();
                break;
            case "marker":
                w.F.Add(Marker, Watermark(Time(30)));
                break;
            default:
                w.F.Add(Marker, "cut off");
                break;
        }

        await w.F.Store.StartAsync(Ct);

        w.ShouldHoldNothingOfTheKind();
    }

    [Fact]
    public async Task Pending_WithCopiesOlderThanTheWithdrawal_AndALaterGive_BackfillsEverySession()
    {
        await w.GiveAndStoreAsync();
        var older = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        w.F.Add(Cleared, Watermark("2026-12-01T09:00:00.000Z"));
        (await w.F.Answers.SetClearedAtAsync(InsightsConsentKinds.PromptRecords, older, Ct)).ShouldBeTrue();
        w.Answer(ConsentAction.Withdraw, 2);
        w.Answer(ConsentAction.Give, 3);

        await w.F.Store.StartAsync(Ct);

        w.F.Has(Cleared).ShouldBeFalse();
        w.ClearedInRecord.ShouldBe(ConsentTimeState.None);
        var reader = new StandInReader("2026-11-20", "2026-12-10");
        await w.F.Store.BackfillAsync(reader, Ct);
        reader.Read_.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Pending_WithoutAPromptsFolder_IsRefusedAndNotAnsweredEmpty()
    {
        w.Answer(ConsentAction.Give, 1);
        w.Answer(ConsentAction.Withdraw, 2);

        (await w.F.Store.ExportAsync(Ct)).Refusal.ShouldBe(InsightsRefusal.WithdrawPending);
        ((bool?)(await w.F.Store.BuildExportAsync(Ct))["deletionPending"]).ShouldBe(true);
        w.F.Fs.Directory.Exists(w.F.At("prompts")).ShouldBeFalse();
    }

    [Fact]
    public async Task Pending_WithAConsentRecordThatCannotBeReadAtTheCopies_IsNotRecorded()
    {
        await w.GiveAndStoreAsync();
        w.F.Add(Marker, Watermark(Time(0)));
        w.Answer(ConsentAction.Withdraw, 2);
        w.File.BeforeDelete = path =>
        {
            if (path.EndsWith("2026-12.jsonl", StringComparison.OrdinalIgnoreCase))
            {
                w.F.Fs.File.WriteAllText(w.F.At("consents.json"), "cut off");
            }
        };

        await Should.ThrowAsync<IOException>(w.Withdraw);

        w.DoneText.ShouldBeNull();
        w.F.Has(Marker).ShouldBeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Start_PendingWithdrawalThatCannotComplete_DoesNotRepairTheMissingCopy(bool givenAgain)
    {
        await w.GiveAndStoreAsync();
        (await w.F.Answers.SetClearedAtAsync(InsightsConsentKinds.PromptRecords, w.F.Clock.Now, Ct)).ShouldBeTrue();
        w.Answer(ConsentAction.Withdraw, 2);
        if (givenAgain)
        {
            w.Answer(ConsentAction.Give, 3);
        }

        w.FailDeleteOf("2026-12.jsonl");

        await w.F.Store.StartAsync(Ct);

        w.F.Has(December).ShouldBeTrue();
        w.F.Has(Cleared).ShouldBeFalse();
    }

    [Fact]
    public async Task Pending_ACopyLaterThanTheMarker_KeepsTheLaterTime()
    {
        await GiveWithdrawGiveAndMarkerAsync();
        w.F.Add(Cleared, Watermark("2026-12-13T12:00:00.000Z"));

        await w.F.Store.StartAsync(Ct);

        w.F.Text(Cleared).ShouldBe(Watermark("2026-12-13T12:00:00.000Z"));
        w.ClearedAtInRecord.ShouldBe(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
        var reader = new StandInReader("2026-12-13", "2026-12-14");
        (await w.F.Store.BackfillAsync(reader, Ct)).ShouldBe(InsightsWriteResult.Written);
        reader.Read_.ShouldBe(["2026-12-14"]);
    }

    [Fact]
    public async Task Pending_AMarkerOlderThanTheWithdrawal_DoesNotKeepItPending()
    {
        await GiveWithdrawGiveAndMarkerAsync();
        w.F.Add(Marker, Watermark(Time(0)));
        // Neither copy can be written, as in Pending_NoCopyCanHoldTheMarkerTime_KeepsTheMarkerAndStaysPending.
        w.F.Fs.AddFile(w.F.At("consents.json.tmp"), new MockFileData("x") { Attributes = FileAttributes.ReadOnly });
        w.File.BeforeMove = (_, destination) =>
        {
            if (destination.EndsWith("cleared.json", StringComparison.Ordinal))
            {
                throw new IOException("held");
            }
        };

        await w.F.Store.StartAsync(Ct);

        w.DoneText.ShouldBe(DoneFor(2));
        w.F.Has(Marker).ShouldBeFalse();
        w.F.Has(December).ShouldBeFalse();
    }

    [Fact]
    public async Task Delete_UnreadableRecordThatWasWithdrawn_LeavesNothingOnceItReadsAgain()
    {
        await w.GiveAndStoreAsync();
        w.Answer(ConsentAction.Withdraw, 2);
        await w.Withdraw();
        var original = w.F.Text("consents.json");
        w.F.Add("consents.json", "cut off");

        await w.F.Store.DeleteAsync(Ct);

        w.F.Has(Cleared).ShouldBeTrue();
        w.F.Add("consents.json", original);
        await w.F.Store.StartAsync(Ct);
        w.ShouldHoldNothingOfTheKind();
    }

    private async Task GiveWithdrawAndGiveAsync()
    {
        await w.GiveAndStoreAsync();
        w.Answer(ConsentAction.Withdraw, 2);
        await w.Withdraw();
        w.Answer(ConsentAction.Give, 3);
    }

    private async Task GiveWithdrawGiveAndDeleteAsync()
    {
        await GiveWithdrawAndGiveAsync();
        (await w.F.Write(PromptStoreFixture.Draft())).ShouldBe(InsightsWriteResult.Written);
        await w.F.Store.DeleteAsync(Ct);
    }

    /// <summary>A completed withdrawal, a new give with a row, a delete that stopped right after its marker, and a lost record.</summary>
    private async Task GiveWithdrawGiveAndMarkerAsync()
    {
        await GiveWithdrawAndGiveAsync();
        (await w.F.Write(PromptStoreFixture.Draft())).ShouldBe(InsightsWriteResult.Written);
        w.F.Add(Marker, Watermark("2026-12-12T00:00:00.000Z"));
        w.F.Fs.File.Delete(w.F.At(Done));
    }
}
