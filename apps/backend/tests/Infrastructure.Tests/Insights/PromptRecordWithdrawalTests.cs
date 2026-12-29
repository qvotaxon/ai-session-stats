using System;
using System.Collections.Generic;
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

public sealed class PromptRecordWithdrawalTests
{
    private const string Kind = InsightsConsentKinds.PromptRecords;
    private const string DonePath = PromptStoreFixture.Root + @"\prompts.withdraw-done";
    private const string Consents = PromptStoreFixture.Root + @"\consents.json";
    private const string WithdrawnText = "2026-12-01T10:02:00.070Z";

    private readonly PromptStoreFixture f = new();
    private readonly WithdrawalFixture w = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Withdraw_DeletesTheOwnFilesBothCopiesAndTheMarker_AndRecordsTheStoredTime()
    {
        await w.GiveAndStoreAsync();
        w.F.Add(@"prompts\2026-11.jsonl", PromptStoreFixture.Row("n", "2026-11-01", schemaVersion: 9));
        w.F.Add(@"prompts\2026-10.jsonl", "cut off");
        w.F.Add(December + ".tmp", PromptStoreFixture.Row("t", "2026-12-01"));
        w.F.Add(Cleared, WithdrawalFixture.Watermark(WithdrawalFixture.Time(30)));
        w.F.Add(Cleared + ".tmp", WithdrawalFixture.Watermark(WithdrawalFixture.Time(30)));
        w.F.Add(Marker + ".tmp", WithdrawalFixture.Watermark(WithdrawalFixture.Time(30)));
        w.F.Add(Marker, WithdrawalFixture.Watermark(WithdrawalFixture.Time(30)));
        (await w.F.Answers.SetClearedAtAsync(Kind, w.F.Clock.Now, Ct)).ShouldBeTrue();
        w.Answer(ConsentAction.Withdraw, 2);

        await w.Withdraw();

        w.ShouldHoldNothingOfTheKind();
        w.DoneText.ShouldBe(WithdrawalFixture.DoneFor(2));
    }

    [Fact]
    public async Task Withdraw_SomebodyElsesFiles_StayWithTheirFolder()
    {
        await w.GiveAndStoreAsync();
        w.F.Add(@"prompts\2026-09.jsonl", """{"mine":1}""");
        w.F.Add(Marker, """{"mine":1}""");
        w.Answer(ConsentAction.Withdraw, 2);

        await w.Withdraw();

        w.F.Has(@"prompts\2026-09.jsonl").ShouldBeTrue();
        w.F.Has(Marker).ShouldBeTrue();
        w.F.Has(December).ShouldBeFalse();
        w.DoneText.ShouldBe(WithdrawalFixture.DoneFor(2));
    }

    [Fact]
    public async Task Withdraw_OneFileThatCannotBeDeleted_DoesNotKeepTheOthers()
    {
        await w.GiveAndStoreAsync();
        w.F.Add(@"prompts\2026-10.jsonl", PromptStoreFixture.Row("a", "2026-10-01"));
        w.F.Add(@"prompts\2026-11.jsonl", PromptStoreFixture.Row("b", "2026-11-01"));
        w.Answer(ConsentAction.Withdraw, 2);
        w.FailDeleteOf("2026-10.jsonl");

        await Should.ThrowAsync<IOException>(w.Withdraw);

        w.F.Has(@"prompts\2026-11.jsonl").ShouldBeFalse();
        w.F.Has(December).ShouldBeFalse();
        w.DoneText.ShouldBeNull();

        w.Free();
        await w.Withdraw();
        w.ShouldHoldNothingOfTheKind();
    }

    [Theory]
    [InlineData("readable")]
    [InlineData("cut off")]
    public async Task Withdraw_WithAMarker_StoppedAtAnyStep_EndsWithoutCopyOrMarkerAfterARestart(string marker)
    {
        var crashes = 0;
        for (var stopAt = 1; ; stopAt++)
        {
            var run = new WithdrawalFixture();
            await run.GiveAndStoreAsync();
            run.F.Add(Cleared, WithdrawalFixture.Watermark(WithdrawalFixture.Time(30)));
            run.F.Add(Marker, marker == "readable" ? WithdrawalFixture.Watermark(WithdrawalFixture.Time(30)) : marker);
            (await run.F.Answers.SetClearedAtAsync(Kind, run.F.Clock.Now, Ct)).ShouldBeTrue();
            run.Answer(ConsentAction.Withdraw, 2);
            var steps = 0;
            void Step()
            {
                if (++steps == stopAt)
                {
                    throw new Crash();
                }
            }

            run.File.BeforeDelete = _ => Step();
            run.File.BeforeMove = (_, _) => Step();
            var crashed = false;
            try
            {
                await run.Withdraw();
            }
            catch (Crash)
            {
                crashed = true;
            }

            run.Free();
            await run.F.Store.StartAsync(Ct);

            run.ShouldHoldNothingOfTheKind();
            run.DoneText.ShouldBe(WithdrawalFixture.DoneFor(2));
            if (!crashed)
            {
                break;
            }

            crashes++;
        }

        crashes.ShouldBeGreaterThanOrEqualTo(4);
    }

    [Fact]
    public async Task Withdraw_WhileAPerKindDeleteRuns_WaitsAndLeavesNoWatermark()
    {
        await w.GiveAndStoreAsync();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        w.File.BeforeDelete = path =>
        {
            if (path.EndsWith("2026-12.jsonl", StringComparison.Ordinal))
            {
                entered.Set();
                release.Wait(Ct);
            }
        };
        var delete = Task.Run(() => w.F.Store.DeleteAsync(Ct), Ct);
        entered.Wait(Ct);
        w.File.BeforeDelete = null;
        w.Answer(ConsentAction.Withdraw, 2);

        var withdrawal = w.Withdraw();

        withdrawal.IsCompleted.ShouldBeFalse();
        release.Set();
        await delete;
        await withdrawal;
        w.ShouldHoldNothingOfTheKind();
    }

    [Fact]
    public async Task Delete_OfAWithdrawnKind_CompletesTheWithdrawalAndWritesNoMarkerOrWatermark()
    {
        await w.GiveAndStoreAsync();
        w.Answer(ConsentAction.Withdraw, 2);
        var moves = new List<string>();
        w.File.BeforeMove = (_, destination) => moves.Add(Path.GetFileName(destination));

        await w.F.Store.DeleteAsync(Ct);

        w.ShouldHoldNothingOfTheKind();
        w.DoneText.ShouldBe(WithdrawalFixture.DoneFor(2));
        moves.ShouldNotContain("cleared.json");
        moves.ShouldNotContain(Marker);

        await w.F.Store.DeleteAsync(Ct);
        await w.F.Store.StartAsync(Ct);
        w.ShouldHoldNothingOfTheKind();
    }

    [Theory]
    [InlineData("folder flag")]
    [InlineData("watermark")]
    [InlineData("salt")]
    [InlineData("month file")]
    [InlineData("consent start-up")]
    public async Task Withdraw_InEveryPause_StillRuns(string pause)
    {
        var run = new WithdrawalFixture(startupFinished: pause != "consent start-up");
        run.Answer(ConsentAction.Give, 1);
        run.F.Add(December, PromptStoreFixture.Row("a", "2026-12-01"));
        switch (pause)
        {
            case "folder flag":
                run.F.Folders.Reading = SessionInsights.Infrastructure.Tests.Consent.OwnSessionsFixture.Raised();
                break;
            case "watermark":
                run.F.Add(Cleared, "cut off");
                break;
            case "salt":
                run.F.Salt.Hasher = null;
                break;
            case "month file":
                run.F.Add(@"prompts\2026-11.jsonl", "cut off");
                break;
        }

        run.Answer(ConsentAction.Withdraw, 2);

        await run.Withdraw();

        run.ShouldHoldNothingOfTheKind();
    }

    [Fact]
    public async Task Grant_AfterAWithdrawal_StartsWithoutCopiesAndBackfillsEverySession()
    {
        await w.GiveAndStoreAsync();
        w.F.Add(Cleared, WithdrawalFixture.Watermark("2026-12-10T00:00:00.000Z"));
        w.Answer(ConsentAction.Withdraw, 2);
        await w.Withdraw();
        w.Answer(ConsentAction.Give, 3);

        await w.F.Store.GrantAsync(Ct);
        var written = await w.F.Store.BackfillAsync(new StandInReader("2026-12-01", "2026-12-12"), Ct);

        written.ShouldBe(InsightsWriteResult.Written);
        w.F.Has(Cleared).ShouldBeFalse();
        (await w.F.Store.ExportAsync(Ct)).Rows.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Start_AStaleWithdrawalRecordBesideANewConsentRecord_DeletesNothing()
    {
        await w.GiveAndStoreAsync();
        w.F.Add(Done, WithdrawalFixture.DoneFor(2));

        await w.F.Store.StartAsync(Ct);
        await w.F.Store.GrantAsync(Ct);
        await w.F.Store.DailyAsync(Ct);

        w.F.Has(December).ShouldBeTrue();
    }

    [Fact]
    public void WriteWithdrawDone_TheTimeFromTheConsentRecord_IsWrittenByteForByteAndAlone()
    {
        f.Fs.AddFile(Consents, new MockFileData(
            """{"schemaVersion":1,"kinds":{"prompt-records":{"answers":[{"action":"withdraw","textVersion":1,"at":"""
            + $"\"{WithdrawnText}\"" + "}]}}}"));
        var at = KindWithdrawal.Of(f.Record.Load(), InsightsConsentKinds.PromptRecords, null).WithdrawnAt;

        f.Store.WriteWithdrawDone(at.ShouldNotBeNull());

        f.Fs.File.ReadAllText(DonePath).ShouldBe($$"""{"withdrawnAt":"{{WithdrawnText}}"}""");
        KindWithdrawal.Of(f.Record.Load(), InsightsConsentKinds.PromptRecords, f.Store.ReadWithdrawDone()).Pending.ShouldBeFalse();
    }

    [Theory]
    [InlineData("""{"withdrawnAt":"2026-12-01T10:02:00.070Z","more":true}""")]
    [InlineData("""{"withdrawnAt":"2026-12-01T10:02:00.070Z","schemaVersion":9}""")]
    public void ReadWithdrawDone_ARecordOfANewerVersion_StillCounts(string content)
    {
        f.Fs.AddFile(DonePath, new MockFileData(content));

        f.Store.ReadWithdrawDone().ShouldBe(new DateTimeOffset(2026, 12, 1, 10, 2, 0, 70, TimeSpan.Zero));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("cut off")]
    [InlineData("[1]")]
    [InlineData("""{"withdrawnAt":null}""")]
    [InlineData("""{"withdrawnAt":5}""")]
    [InlineData("""{"withdrawnAt":"yesterday"}""")]
    [InlineData("""{"other":"2026-12-01T10:02:00.070Z"}""")]
    [InlineData("""{"withdrawnAt":"2026-12-01T10:02:00.070Z","withdrawnAt":"2026-12-01T10:02:00.070Z"}""")]
    public void ReadWithdrawDone_NoReadableRecord_IsNull(string? content)
    {
        if (content is not null)
        {
            f.Fs.AddFile(DonePath, new MockFileData(content));
        }

        f.Store.ReadWithdrawDone().ShouldBeNull();
    }
}
