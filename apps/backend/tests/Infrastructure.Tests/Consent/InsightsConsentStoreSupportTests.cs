using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Tests.Snapshots;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Consent.ConsentFixture;
using static SessionInsights.Infrastructure.Tests.TestSupport;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>Notification, withdrawal times and delete watermarks of the developer-insights kinds (issue #620).</summary>
public sealed class InsightsConsentStoreSupportTests
{
    private const string Prompts = InsightsConsentKinds.PromptRecords;
    private const string Ratings = InsightsConsentKinds.EffortRatings;
    private const string Outcomes = InsightsConsentKinds.BuildTestOutcomes;

    private static readonly CancellationToken Ct = CancellationToken.None;

    private static readonly DateTimeOffset Instant = new(2026, 12, 10, 8, 0, 0, TimeSpan.Zero);

    /// <summary>The fixture with a catalogue that knows the three kinds, and a service that notifies.</summary>
    private sealed class Setup
    {
        public Setup()
        {
            foreach (var kind in new[] { Prompts, Ratings, Outcomes })
            {
                F.Versions[kind] = 1;
            }

            Insights = new InsightsConsent(F.Store, F.Snapshots, Logger);
            Service = new ConsentService(F.Store, F.Reader, F.Snapshots, F.Catalogue, F.Clock, insights: Insights);
        }

        public ConsentFixture F { get; } = new();

        public ListLogger<InsightsConsent> Logger { get; } = new();

        public InsightsConsent Insights { get; }

        public ConsentService Service { get; }

        public string Entry(string kind) => JsonNode.Parse(F.ReadConsents())!["kinds"]![kind]?.ToJsonString() ?? "";

        public string Actions(string kind) =>
            string.Join(',', JsonNode.Parse(F.ReadConsents())!["kinds"]![kind]!["answers"]!.AsArray().Select(a => (string)a!["action"]!));
    }

    [Theory]
    [InlineData(Prompts)]
    [InlineData(Ratings)]
    [InlineData(Outcomes)]
    public async Task InsightsKind_GoesThroughTheStatesOfAKindAlone(string kind)
    {
        var s = new Setup();
        s.F.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)) + "," + Kind(ConsentKinds.AgentNames, Answer("give", 1, 2)));
        var others = new[] { ConsentKinds.UsageHistory, ConsentKinds.AgentNames, Prompts, Ratings, Outcomes }.Where(k => k != kind).ToList();
        var before = others.Select(s.Entry).ToList();

        s.Service.StateOf(kind).ShouldBe(ConsentState.NotAsked);
        await s.Service.DeclineAsync(kind, Ct);
        s.Service.StateOf(kind).ShouldBe(ConsentState.Declined);
        await s.Service.GiveAsync(kind, Ct);
        s.Service.StateOf(kind).ShouldBe(ConsentState.Given);
        s.F.Versions[kind] = 2;
        s.Service.StateOf(kind).ShouldBe(ConsentState.NewTextPending);
        await s.Service.DeclineAsync(kind, Ct);
        s.Service.StateOf(kind).ShouldBe(ConsentState.NewTextDeclined);
        await s.Service.WithdrawAsync(kind, ConsentSurface.Settings, Ct);
        s.Service.StateOf(kind).ShouldBe(ConsentState.Withdrawn);

        others.Select(s.Entry).ShouldBe(before);
    }

    [Theory]
    [InlineData(Prompts)]
    [InlineData(Ratings)]
    [InlineData(Outcomes)]
    public async Task Changed_GiveAndWithdrawal_RaisedAfterTheAnswerIsStored(string kind)
    {
        var s = new Setup();
        var seen = new List<(ConsentChange Change, string Stored)>();
        s.Insights.Changed += change => seen.Add((change, s.Actions(change.ConsentKind)));

        await s.Service.GiveAsync(kind, Ct);
        await s.Service.WithdrawAsync(kind, Ct);
        await s.Service.WithdrawAsync(kind, Ct);

        seen.ShouldBe(
        [
            (new ConsentChange(kind, ConsentAction.Give), "give"),
            (new ConsentChange(kind, ConsentAction.Withdraw), "give,withdraw"),
            (new ConsentChange(kind, ConsentAction.Withdraw), "give,withdraw"),
        ]);
    }

    [Fact]
    public async Task Changed_DeclineOtherKindOrAnswerNotStored_NotRaised()
    {
        var s = new Setup();
        var seen = new List<ConsentChange>();
        s.Insights.Changed += seen.Add;

        await s.Service.DeclineAsync(Prompts, Ct);
        await s.Service.GiveAsync(ConsentKinds.UsageHistory, Ct);
        await s.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct);
        s.F.Files.Succeeds = false;
        (await new ConsentService(new ConsentStore(s.F.Fs, Options(), s.F.Files), s.F.Reader, s.F.Snapshots, s.F.Catalogue, s.F.Clock, insights: s.Insights)
            .GiveAsync(Ratings, Ct)).ShouldBe(ConsentChangeResult.FileNotRestricted);

        seen.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(Prompts)]
    [InlineData(Ratings)]
    [InlineData(Outcomes)]
    public async Task Changed_SubscriberFails_AnswersStoredAndWithdrawalTimeStillRead(string kind)
    {
        var s = new Setup();
        var others = 0;
        s.Insights.Changed += _ => throw new InvalidOperationException("secret detail");
        s.Insights.Changed += _ => others++;
        await s.Service.GiveAsync(kind, Ct);

        (await s.Service.WithdrawAsync(kind, ConsentSurface.Settings, Ct)).ShouldBe(ConsentChangeResult.Done);
        var withdrawn = s.Insights.ReadLatestWithdrawal(kind);
        (await s.Service.GiveAsync(kind, Ct)).ShouldBe(ConsentChangeResult.Done);

        withdrawn.State.ShouldBe(ConsentTimeState.Ok);
        s.Insights.ReadLatestWithdrawal(kind).ShouldBe(withdrawn);
        s.Actions(kind).ShouldBe("give,withdraw,give");
        others.ShouldBe(3, "one failing subscriber does not stop the next");
        s.Logger.Entries.Count.ShouldBe(3);
        s.Logger.Entries.ShouldAllBe(e => e.Level == LogLevel.Warning && e.Message.Contains(nameof(InvalidOperationException), StringComparison.Ordinal));
        s.Logger.Entries.ShouldAllBe(e => !e.Message.Contains("secret detail", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(Prompts)]
    [InlineData(Ratings)]
    [InlineData(Outcomes)]
    public async Task Changed_Handler_CanTakeTheConsentLockAgain(string kind)
    {
        var s = new Setup();
        var taken = new List<bool>();

        // A free lock is taken at once; while the consent layer still held it, the task would be unfinished.
        s.Insights.Changed += _ => taken.Add(s.F.Snapshots.RunExclusiveAsync(_ => { }, Ct).IsCompletedSuccessfully);

        await s.Service.GiveAsync(kind, Ct);
        await s.Service.WithdrawAsync(kind, Ct);

        taken.ShouldBe([true, true]);
    }

    [Fact]
    public void ReadLatestWithdrawal_NoRecordThenUnreadableRecord_NoneThenUnreadable()
    {
        var s = new Setup();
        s.Insights.ReadLatestWithdrawal(Prompts).State.ShouldBe(ConsentTimeState.None);
        s.F.WriteRoot("consents.json", "not json");

        s.Insights.ReadLatestWithdrawal(Prompts).State.ShouldBe(ConsentTimeState.Unreadable);
        s.Insights.ReadClearedAt(Prompts).State.ShouldBe(ConsentTimeState.Unreadable);
    }

    [Theory]
    [InlineData(Prompts)]
    [InlineData(Outcomes)]
    public async Task ClearedAt_WithoutAGive_IsWrittenReadAndRemoved(string kind)
    {
        var s = new Setup();
        s.F.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)) + "," + Kind(kind, Answer("give", 1, 2), Answer("withdraw", 1, 3)));
        var history = s.Entry(ConsentKinds.UsageHistory);
        s.Insights.ReadClearedAt(kind).State.ShouldBe(ConsentTimeState.None);

        // Rounded up: a truncated watermark would let a row from just before the delete back in.
        (await s.Insights.SetClearedAtAsync(kind, Instant.AddTicks(1), Ct)).ShouldBeTrue();
        (await s.Insights.SetClearedAtAsync(kind, Instant.AddDays(-1), Ct)).ShouldBeTrue();

        s.Insights.ReadClearedAt(kind).ShouldBe(new ConsentTimeRead(ConsentTimeState.Ok, Instant.AddMilliseconds(1)));
        s.Actions(kind).ShouldBe("give,withdraw");
        s.Entry(ConsentKinds.UsageHistory).ShouldBe(history);

        (await s.Insights.RemoveClearedAtAsync(kind, Ct)).ShouldBeTrue();
        s.Insights.ReadClearedAt(kind).State.ShouldBe(ConsentTimeState.None);
        s.Actions(kind).ShouldBe("give,withdraw");
    }

    [Fact]
    public async Task ClearedAt_KindWithoutAnEntry_EntryCreatedAndKindStaysNotAsked()
    {
        var s = new Setup();
        s.F.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)));

        (await s.Insights.SetClearedAtAsync(Prompts, Instant, Ct)).ShouldBeTrue();

        s.Insights.ReadClearedAt(Prompts).At.ShouldBe(Instant);
        s.Service.StateOf(Prompts).ShouldBe(ConsentState.NotAsked);
    }

    [Fact]
    public async Task ClearedAt_UsageHistoryWithdrawal_KeepsTheInsightsWatermark()
    {
        var s = new Setup();
        s.F.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)));
        await s.Insights.SetClearedAtAsync(Prompts, Instant, Ct);

        await s.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct);

        s.Insights.ReadClearedAt(Prompts).At.ShouldBe(Instant);
    }

    [Theory]
    [InlineData(Ratings)]
    [InlineData(ConsentKinds.UsageHistory)]
    [InlineData(ConsentKinds.AgentNames)]
    public async Task ClearedAt_KindWithoutAWatermarkHere_Refused(string kind)
    {
        var s = new Setup();

        Should.Throw<ArgumentOutOfRangeException>(() => s.Insights.ReadClearedAt(kind));
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => s.Insights.SetClearedAtAsync(kind, Instant, Ct));
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => s.Insights.RemoveClearedAtAsync(kind, Ct));
    }

    [Theory]
    [InlineData("\"yesterday\"")]
    [InlineData("5")]
    [InlineData("{}")]
    public async Task ClearedAt_UnreadableValue_AffectsOnlyThatKind(string value)
    {
        var s = new Setup();
        s.F.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)) + ",\"" + Prompts + "\":{\"clearedAt\":" + value + "}");

        s.Insights.ReadClearedAt(Prompts).State.ShouldBe(ConsentTimeState.Unreadable);
        s.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.Given);
        await s.Service.GiveAsync(Ratings, Ct);
        s.F.AsideFiles().ShouldBeEmpty();
        s.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.Given);

        // The next delete of the kind replaces the value.
        (await s.Insights.SetClearedAtAsync(Prompts, Instant, Ct)).ShouldBeTrue();
        s.Insights.ReadClearedAt(Prompts).At.ShouldBe(Instant);
    }

    [Fact]
    public async Task ClearedAt_NoRecord_NothingCreated()
    {
        var s = new Setup();

        (await s.Insights.SetClearedAtAsync(Prompts, Instant, Ct)).ShouldBeFalse();
        (await s.Insights.RemoveClearedAtAsync(Prompts, Ct)).ShouldBeTrue();

        s.F.AllFiles().ShouldBeEmpty();
        s.F.Fs.Directory.Exists(s.F.Root).ShouldBeFalse();
    }

    [Fact]
    public async Task ClearedAt_UnreadableRecord_NotRenamedOrChanged()
    {
        var s = new Setup();
        s.F.WriteRoot("consents.json", "not json");

        (await s.Insights.SetClearedAtAsync(Prompts, Instant, Ct)).ShouldBeFalse();
        (await s.Insights.RemoveClearedAtAsync(Prompts, Ct)).ShouldBeFalse();

        s.F.ReadConsents().ShouldBe("not json");
        s.F.AllFiles().ShouldBe(["consents.json"]);
    }

    [Fact]
    public async Task ClearedAt_FileCannotBeRestricted_False()
    {
        var s = new Setup();
        s.F.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)));
        var stored = s.F.ReadConsents();
        s.F.Files.Succeeds = false;

        (await s.Insights.SetClearedAtAsync(Prompts, Instant, Ct)).ShouldBeFalse();

        s.F.ReadConsents().ShouldBe(stored);
    }

    [Fact]
    public async Task Registration_ConsentServiceNotifiesTheOneInsightsConsent()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IFileSystem>(new MockFileSystem());
        services.AddSingleton(Options());
        services.AddLogging();
        services.AddInfrastructure();
        services.AddSingleton<IConsentFileAccess>(new FakeFileAccess());
        services.AddSingleton(new ConsentCatalogue(new Dictionary<string, int> { [Prompts] = 1 }));
        await using var provider = services.BuildServiceProvider();
        var seen = new List<ConsentChange>();
        provider.GetRequiredService<IInsightsConsent>().Changed += seen.Add;

        var shown = new ConsentShown(1, 1, ConsentTextVariant.DefaultFolder, ConsentTextForm.Normal, ConsentSurface.Settings);
        await provider.GetRequiredService<IConsentService>().GiveAsync(Prompts, shown, Ct);

        seen.ShouldBe([new ConsentChange(Prompts, ConsentAction.Give)]);
    }

    [Fact]
    public void NoNetworkScan_CoversTheInsightsConsentCode()
    {
        // The scan of NoNetworkTests takes these two namespaces; this pins that the code of #620 lives in them and names no network type.
        var types = NoNetworkScan.TypesIn(typeof(IInsightsConsent).Assembly, NoNetworkScan.SnapshotsApplication)
            .Concat(NoNetworkScan.TypesIn(typeof(InsightsConsent).Assembly, NoNetworkScan.ConsentInfrastructure))
            .ToList();

        types.ShouldContain(typeof(InsightsConsent));
        types.ShouldContain(typeof(IInsightsConsent));
        types.ShouldContain(typeof(ConsentChange));
        NoNetworkScan.ReferencedTypes(typeof(InsightsConsent)).ShouldNotContain(t => NoNetworkScan.IsNetworkOrProcess(t));
    }
}
