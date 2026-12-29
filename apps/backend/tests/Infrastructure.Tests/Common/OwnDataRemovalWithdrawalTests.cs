using System;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Common;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Infrastructure.Insights;
using SessionInsights.Infrastructure.Tests.Insights;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Common;

/// <summary>Uninstall and the files a withdrawal leaves (#627, T23 and T24).</summary>
public sealed class OwnDataRemovalWithdrawalTests
{
    private const string Kind = InsightsConsentKinds.PromptRecords;
    private const string Done = "prompts.withdraw-done";
    private const string DoneTemp = "prompts.withdraw-done.tmp";
    private const string OutcomesLock = "outcomes.lock";
    private const string Record = """{"withdrawnAt":"2026-12-01T10:02:00.070Z"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("")]
    [InlineData(Record)]
    [InlineData("{\"withdr")]
    public async Task Run_AfterTheStoreWroteAndWithdrew_LeavesNothing(string leftoverTemp)
    {
        var f = new OwnDataRemovalFixture();
        var app = new PromptStoreFixture(f.Fs, realSalt: true);
        Answer(app, ConsentAction.Give, 1);
        (await app.Write(PromptStoreFixture.Draft())).ShouldBe(InsightsWriteResult.Written);
        await app.Store.DeleteAsync(Ct);
        Answer(app, ConsentAction.Withdraw, 2);
        app.Gate.Given.Clear();
        await app.Store.WithdrawDeleteAsync(Ct);
        f.Has(Done).ShouldBeTrue();
        f.Has(OutcomesLock).ShouldBeTrue();
        f.Add(DoneTemp, leftoverTemp);

        var result = f.Run();

        result.Left.ShouldBeEmpty();
        result.Outcome.ShouldBe(OwnDataRemovalOutcome.Removed);
        f.Fs.Directory.GetFileSystemEntries(f.Root).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(Done, """{"other":1}""")]
    [InlineData(Done, """{"withdrawnAt":"soon"}""")]
    [InlineData(DoneTemp, "somebody else's text")]
    [InlineData(OutcomesLock, "somebody else's text")]
    public void Run_SomebodyElsesFileUnderAName_StaysAndIsNamed(string name, string content)
    {
        var f = new OwnDataRemovalFixture();
        f.Add(name, content);

        var result = f.Run();

        f.Has(name).ShouldBeTrue();
        result.Left.ShouldContain(name);
        result.Outcome.ShouldBe(OwnDataRemovalOutcome.Incomplete);
    }

    [Fact]
    public void Run_SomebodyElsesTempFileBesideTheOwnRecord_StaysAndIsNamed()
    {
        var f = new OwnDataRemovalFixture();
        f.Add(Done, Record);
        f.Add(DoneTemp, """{"mine":1}""");

        var result = f.Run();

        f.Has(Done).ShouldBeFalse();
        f.Has(DoneTemp).ShouldBeTrue();
        result.Left.ShouldContain(DoneTemp);
    }

    [Fact]
    public void Run_OutcomesLockBesideAnOutcomesFolder_Stays()
    {
        var f = new OwnDataRemovalFixture();
        f.Add(OutcomesLock);
        f.Add(@"outcomes\other.txt", "somebody else's text");

        var result = f.Run();

        f.Has(OutcomesLock).ShouldBeTrue();
        result.Left.ShouldContain(OutcomesLock);
    }

    private static void Answer(PromptStoreFixture app, ConsentAction action, int minute)
    {
        var record = app.Record.Load();
        record.Append(Kind, new ConsentAnswer(action, 1, new DateTimeOffset(2026, 12, 1, 10, minute, 0, TimeSpan.Zero), null, null, null, null, null));
        app.Record.Write(record).ShouldBeTrue();
    }
}
