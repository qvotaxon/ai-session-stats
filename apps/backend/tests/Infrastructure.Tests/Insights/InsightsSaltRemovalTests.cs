using System;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Insights;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

public sealed class InsightsSaltRemovalTests
{
    private const string Salt = @"insights\insights-salt.json";
    private const string SaltText = """{"saltId":"old","salt":"c2FsdA==","schemaVersion":1}""";
    private const string Temp = Salt + ".0123456789abcdef0123456789abcdef.tmp";

    private readonly PromptStoreFixture f = new(realSalt: true);

    public InsightsSaltRemovalTests() => f.Gate.Given.Clear();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Records an answer in the consent record only; the gate of the fixture is left alone.</summary>
    internal static void Record(PromptStoreFixture f, string kind, ConsentAction action, int minute = 1)
    {
        var record = f.Record.Load();
        var at = new DateTimeOffset(2026, 12, 1, 10, minute, 0, TimeSpan.Zero);
        record.Append(kind, new ConsentAnswer(action, 1, at, null, null, null, null, null));
        f.Record.Write(record).ShouldBeTrue();
    }

    [Theory]
    [InlineData("nothing left", false)]
    [InlineData("all withdrawn", false)]
    [InlineData("another kind given", true)]
    [InlineData("new text declined", true)]
    [InlineData("given by the gate only", true)]
    [InlineData("month file without consent", true)]
    [InlineData("database", true)]
    [InlineData("unreadable consent record", true)]
    public async Task TheSalt_GoesOnlyWithoutConsentAndWithoutData(string situation, bool stays)
    {
        f.Add(Salt, SaltText);
        switch (situation)
        {
            case "all withdrawn":
                Record(f, InsightsConsentKinds.PromptRecords, ConsentAction.Give);
                Record(f, InsightsConsentKinds.PromptRecords, ConsentAction.Withdraw, 2);
                Record(f, InsightsConsentKinds.EffortRatings, ConsentAction.Give);
                Record(f, InsightsConsentKinds.EffortRatings, ConsentAction.Withdraw, 2);
                break;
            case "another kind given":
                Record(f, InsightsConsentKinds.EffortRatings, ConsentAction.Give);
                break;
            case "new text declined":
                Record(f, InsightsConsentKinds.BuildTestOutcomes, ConsentAction.Give);
                Record(f, InsightsConsentKinds.BuildTestOutcomes, ConsentAction.Decline, 2);
                break;
            case "given by the gate only":
                f.Gate.Given.Add(InsightsConsentKinds.BuildTestOutcomes);
                break;
            case "month file without consent":
                f.Add(@"outcomes\2026-12.jsonl", """{"commandCategory":"dotnet:test"}""");
                break;
            case "database":
                f.Add(@"insights\insights.db", "x");
                break;
            case "unreadable consent record":
                f.Add("consents.json", "cut off");
                break;
        }

        await f.Purge();

        f.Has(Salt).ShouldBe(stays);
    }

    [Theory]
    [InlineData("withdraw")]
    [InlineData("delete")]
    [InlineData("daily")]
    public async Task TheSalt_AfterTheLastDataIsDeleted_Goes(string by)
    {
        Record(f, InsightsConsentKinds.PromptRecords, ConsentAction.Give);
        Record(f, InsightsConsentKinds.PromptRecords, ConsentAction.Withdraw, 2);
        f.Add(@"prompts\2026-12.jsonl", PromptStoreFixture.Row("a", "2026-12-01"));
        f.Add(Salt, SaltText);

        await (by switch
        {
            "withdraw" => f.Store.WithdrawDeleteAsync(Ct),
            "delete" => f.Store.DeleteAsync(Ct),
            _ => f.Store.DailyAsync(Ct),
        });

        f.Has(Salt).ShouldBeFalse();
        f.Fs.Directory.Exists(f.At("insights")).ShouldBeFalse();
    }

    [Fact]
    public async Task ADamagedSalt_Goes_AndTheNextGrantMakesANewOne()
    {
        f.Add(Salt, "cut off");
        await f.Purge();
        f.Has(Salt).ShouldBeFalse();

        Record(f, InsightsConsentKinds.PromptRecords, ConsentAction.Give);
        f.Gate.Given.Add(InsightsConsentKinds.PromptRecords);
        await f.Store.GrantAsync(Ct);

        f.Text(Salt).ShouldContain("saltId");
    }

    [Fact]
    public async Task SomebodyElsesFileUnderTheNameOfTheSalt_Stays()
    {
        f.Add(Salt, """{"mine":1}""");

        await f.Purge();

        f.Has(Salt).ShouldBeTrue();
    }

    [Fact]
    public async Task ALeftoverTempOfTheSalt_Goes_AlsoWhenTheSaltStays()
    {
        Record(f, InsightsConsentKinds.EffortRatings, ConsentAction.Give);
        f.Add(Salt, SaltText);
        f.Add(Temp, SaltText);

        await f.Purge();

        f.Has(Temp).ShouldBeFalse();
        f.Has(Salt).ShouldBeTrue();
    }

    [Fact]
    public async Task AnEmptyInsightsFolderThatTheRemovalDidNotEmpty_Stays()
    {
        f.Fs.AddDirectory(f.At("insights"));

        await f.Purge();

        f.Fs.Directory.Exists(f.At("insights")).ShouldBeTrue();
    }

    [Fact]
    public async Task ThePurgeOfTheLastMonthFileOfAKindWithoutConsent_TakesTheSalt()
    {
        f.Add(Salt, SaltText);
        f.Add(@"prompts\2024-01.jsonl", PromptStoreFixture.Row("a", "2024-01-05"));

        await f.Purge();

        f.Has(@"prompts\2024-01.jsonl").ShouldBeFalse();
        f.Has(Salt).ShouldBeFalse();
    }

    [Fact]
    public async Task AUserWithNothing_GetsNoLockFile()
    {
        await f.Purge();
        await f.Store.DailyAsync(Ct);
        await f.Store.DeleteAsync(Ct);
        await f.Store.WithdrawDeleteAsync(Ct);

        f.Fs.AllFiles.ShouldBeEmpty();
    }
}
