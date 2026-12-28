using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Consent.ConsentFixture;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>The consent layer with the three developer-insights kinds (issue #620), over an explicit catalogue: the default one has no text for them.</summary>
public sealed class InsightsConsentTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private static readonly string Names = System.IO.Path.Combine("names", "2026-12.jsonl");

    private const string Journal = "write-pending.json";

    private static ConsentFixture Fixture()
    {
        var f = new ConsentFixture();
        foreach (var kind in new[] { InsightsConsentKinds.PromptRecords, InsightsConsentKinds.EffortRatings, InsightsConsentKinds.BuildTestOutcomes })
        {
            f.Versions[kind] = 1;
        }

        return f;
    }

    private static string FolderText(ConsentFixture f, string name) => f.Fs.File.ReadAllText(f.Fs.Path.Combine(f.Folder, name));

    private static string Entry(ConsentFixture f, string kind) => JsonNode.Parse(f.ReadConsents())!["kinds"]![kind]!.ToJsonString();

    [Theory]
    [InlineData(InsightsConsentKinds.PromptRecords)]
    [InlineData(InsightsConsentKinds.EffortRatings)]
    [InlineData(InsightsConsentKinds.BuildTestOutcomes)]
    public async Task Withdraw_InsightsKind_LeavesAgentNamesJournalAndOtherEntries(string kind)
    {
        var f = Fixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)) + "," + Kind(ConsentKinds.AgentNames, Answer("give", 1, 2)) + "," + Kind(kind, Answer("give", 1, 3)));
        f.WriteFolder(Names, "{\"names\":\"stored\"}");
        f.WriteFolder(Journal, "not readable");
        var history = Entry(f, ConsentKinds.UsageHistory);
        var names = Entry(f, ConsentKinds.AgentNames);

        (await f.Service.WithdrawAsync(kind, Ct)).ShouldBe(ConsentChangeResult.Done);

        f.Service.StateOf(kind).ShouldBe(ConsentState.Withdrawn);
        FolderText(f, Names).ShouldBe("{\"names\":\"stored\"}");
        FolderText(f, Journal).ShouldBe("not readable");
        f.Fs.Directory.GetFiles(f.Folder, "*", System.IO.SearchOption.AllDirectories).Length.ShouldBe(2);
        Entry(f, ConsentKinds.UsageHistory).ShouldBe(history);
        Entry(f, ConsentKinds.AgentNames).ShouldBe(names);
    }

    [Theory]
    [InlineData(InsightsConsentKinds.PromptRecords)]
    [InlineData(InsightsConsentKinds.EffortRatings)]
    [InlineData(InsightsConsentKinds.BuildTestOutcomes)]
    public async Task Give_InsightsKind_DoesNotFinishAnAgentNamesWithdrawal(string kind)
    {
        var f = Fixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)) + "," + Kind(ConsentKinds.AgentNames, Answer("give", 1, 2), Answer("withdraw", 1, 3)));
        f.WriteFolder(Names, "{\"names\":\"stored\"}");
        f.WriteFolder(Journal, "not readable");
        var history = Entry(f, ConsentKinds.UsageHistory);
        var names = Entry(f, ConsentKinds.AgentNames);

        (await f.Service.GiveAsync(kind, Ct)).ShouldBe(ConsentChangeResult.Done);

        f.Service.StateOf(kind).ShouldBe(ConsentState.Given);
        FolderText(f, Names).ShouldBe("{\"names\":\"stored\"}");
        FolderText(f, Journal).ShouldBe("not readable");
        Entry(f, ConsentKinds.UsageHistory).ShouldBe(history);
        Entry(f, ConsentKinds.AgentNames).ShouldBe(names);
    }
}
