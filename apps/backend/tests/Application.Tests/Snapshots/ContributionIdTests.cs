using System;
using System.Linq;
using System.Text.RegularExpressions;
using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.Snapshots;

public sealed class ContributionIdTests
{
    private static readonly DateOnly Day = new(2026, 12, 20);

    [Fact]
    public void ContributionId_SameSliceTwice_SameId() =>
        ContributionId.ForSlice("claude", "s1", ContributionId.MainFileKey, Day, "m1")
            .ShouldBe(ContributionId.ForSlice("claude", "s1", ContributionId.MainFileKey, Day, "m1"));

    [Fact]
    public void ContributionId_DifferentFileDayOrModel_DifferentId()
    {
        var ids = new[]
        {
            ContributionId.ForSlice("claude", "s1", ContributionId.MainFileKey, Day, "m1"),
            ContributionId.ForSlice("claude", "s1", ContributionId.FileKey("subagents/agent-1.jsonl"), Day, "m1"),
            ContributionId.ForSlice("claude", "s1", ContributionId.MainFileKey, Day.AddDays(1), "m1"),
            ContributionId.ForSlice("claude", "s1", ContributionId.MainFileKey, Day, "m2"),
            ContributionId.ForSlice("copilot", "s1", ContributionId.MainFileKey, Day, "m1"),
            ContributionId.ForSlice("claude", "s2", ContributionId.MainFileKey, Day, "m1"),
        };

        ids.Distinct().Count().ShouldBe(ids.Length);
    }

    [Fact]
    public void ContributionId_ModellessSlice_DistinctFromModelSlices()
    {
        var modelless = ContributionId.ForSlice("claude", "s1", ContributionId.MainFileKey, Day, null);

        modelless.ShouldNotBe(ContributionId.ForSlice("claude", "s1", ContributionId.MainFileKey, Day, "m1"));
        modelless.ShouldBe(ContributionId.ForSlice("claude", "s1", ContributionId.MainFileKey, Day, null));
    }

    [Fact]
    public void ContributionId_SessionTotal_DistinctFromEverySlice()
    {
        var total = ContributionId.ForSessionTotal("copilot", "s1", SessionTotalKinds.PremiumRequests);

        total.ShouldNotBe(ContributionId.ForSessionTotal("copilot", "s1", SessionTotalKinds.NanoAiu));
        total.ShouldNotBe(ContributionId.ForSlice("copilot", "s1", ContributionId.MainFileKey, Day, null));
        total.ShouldNotBe(ContributionId.ForSlice("copilot", "s1", SessionTotalKinds.PremiumRequests, Day, null));
    }

    [Fact]
    public void ContributionId_SessionTotalPerModel_DistinctPerModel() =>
        ContributionId.ForSessionTotal("copilot", "s1", SessionTotalKinds.Model("m1"))
            .ShouldNotBe(ContributionId.ForSessionTotal("copilot", "s1", SessionTotalKinds.Model("m2")));

    [Fact]
    public void ContributionId_HoldsNoPathOrFileName()
    {
        const string fileName = "agent-secret-name.jsonl";
        var fileKey = ContributionId.FileKey(fileName);
        var id = ContributionId.ForSlice("claude", "s1", fileKey, Day, "m1");

        fileKey.ShouldNotContain("secret");
        Regex.IsMatch(fileKey, "^[0-9a-f]{64}$").ShouldBeTrue();
        Regex.IsMatch(id, "^[0-9a-f]{64}$").ShouldBeTrue();
        ContributionId.FileKey(null).ShouldBe("main");
    }
}
