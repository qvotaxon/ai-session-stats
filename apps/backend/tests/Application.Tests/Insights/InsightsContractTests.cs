using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using SessionInsights.Application.Insights;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.Insights;

public sealed class InsightsContractTests
{
    // Copied from docs/metrics.md ("Stored fields"), on purpose and not parsed from it. A new field changes this list in the pull
    // request that adds it. agentWorkingMs is not stored; promptLengthWords and the event flags never are.
    private static readonly string[] PromptFields =
        ["contextTokens", "day", "permissionWaits", "projectHash", "promptId", "promptIndex", "saltId", "sessionId", "source"];

    private static readonly string[] RatingFields = ["projectHash", "ratedAt", "rating", "saltId", "sessionId", "source"];

    private static readonly string[] OutcomeFields =
        ["allowlistVersion", "commandCategory", "day", "failures", "projectHash", "runs", "saltId", "sessionId", "source"];

    private static string[] Names(object record) =>
        [.. JsonSerializer.SerializeToNode(record, record.GetType(), JsonSerializerOptions.Web).ShouldNotBeNull().AsObject().Select(p => p.Key).Order(StringComparer.Ordinal)];

    private static readonly PromptRecord Prompt = new()
    {
        Source = "claude", SessionId = "s", ProjectHash = "p", SaltId = "k", PromptId = "1", PromptIndex = 0, Day = new DateOnly(2026, 12, 1),
    };

    [Fact]
    public void ConsentKinds_EqualTheCatalogueNames()
    {
        InsightsConsentKinds.PromptRecords.ShouldBe("prompt-records");
        InsightsConsentKinds.EffortRatings.ShouldBe("effort-ratings");
        InsightsConsentKinds.BuildTestOutcomes.ShouldBe("build-test-outcomes");
    }

    [Fact]
    public void AnalysisConsentKinds_AreTheFourNames()
    {
        AnalysisConsentKinds.AiPromptAnalysis.ShouldBe("ai-prompt-analysis");
        AnalysisConsentKinds.BuildFolderSizes.ShouldBe("build-folder-sizes");
        AnalysisConsentKinds.RepositorySetup.ShouldBe("repository-setup");
        AnalysisConsentKinds.GitHistory.ShouldBe("git-history");
        AnalysisConsentKinds.All.ShouldBe(["ai-prompt-analysis", "build-folder-sizes", "repository-setup", "git-history"]);
    }

    [Fact]
    public void PromptRecord_HoldsTheListedFieldsOnly_EvenWhenMeasuresAreNull() =>
        Names(Prompt).ShouldBe(PromptFields);

    [Fact]
    public void EffortRating_HoldsTheListedFieldsOnly() =>
        Names(new EffortRating { Source = "claude", SessionId = "s", ProjectHash = "p", SaltId = "k", Rating = EffortRatingValue.HardGoing, RatedAt = DateTimeOffset.UnixEpoch })
            .ShouldBe(RatingFields);

    [Fact]
    public void BuildTestOutcome_HoldsTheListedFieldsOnly() =>
        Names(new BuildTestOutcome { Source = "claude", SessionId = "s", Day = new DateOnly(2026, 12, 1), ProjectHash = "p", SaltId = "k", CommandCategory = "dotnet:build", AllowlistVersion = "1", Runs = 2, Failures = 1 })
            .ShouldBe(OutcomeFields);

    [Theory]
    [InlineData("promptLengthWords")]
    [InlineData("agentWorkingMs")]
    [InlineData("hadEdit")]
    [InlineData("interruption")]
    public void PromptRecord_DoesNotHoldFieldsThatAreNotStored(string field) => Names(Prompt).ShouldNotContain(field);

    [Fact]
    public void ReadRefusal_IsNotAnEmptyResult()
    {
        var empty = InsightsRead<PromptRecord>.Of([]);
        var refused = InsightsRead<PromptRecord>.Refused(InsightsRefusal.WithdrawPending);

        refused.IsRefused.ShouldBeTrue();
        refused.Refusal.ShouldBe(InsightsRefusal.WithdrawPending);
        refused.Rows.ShouldBeEmpty();
        empty.IsRefused.ShouldBeFalse();
        empty.ShouldNotBe(refused);
    }
}
