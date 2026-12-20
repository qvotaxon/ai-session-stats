using System;
using System.Linq;
using System.Text.RegularExpressions;
using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.Snapshots;

public sealed class ContributionIdTests
{
    private static readonly DateOnly s_day = new(2026, 12, 20);

    // Golden values: the SHA-256 of the exact text of ADR-0008 (amendment of 2026-12-20), computed outside this code.
    [Fact]
    public void ContributionId_Slice_MatchesAdrText() =>
        ContributionId.ForSlice("claude", "s1", ContributionId.MainFileKey, s_day, "m1")
            .ShouldBe("bbf49fd9f0bdb1e8ed6b39f77463b18f7f4f0779d64fe042260164e0dedd7d60"); // v1|claude|s1|main|2026-12-20|m1

    [Fact]
    public void ContributionId_ModellessSlice_MatchesAdrText() =>
        ContributionId.ForSlice("claude", "s1", ContributionId.MainFileKey, s_day, null)
            .ShouldBe("36a555e80f8b99f6eec5f302a0929677d203422928df80135afb3470a695d1a8"); // v1|claude|s1|main|2026-12-20|

    [Fact]
    public void ContributionId_SessionTotal_MatchesAdrText()
    {
        ContributionId.ForSessionTotal("copilot", "s1", SessionTotalKinds.PremiumRequests)
            .ShouldBe("a300c428da133c4b6ac965834416dc1247a3b8b93a185a2a6cf458691cd4bfa9"); // v1|copilot|s1|session-total:premium-requests
        ContributionId.ForSessionTotal("copilot", "s1", SessionTotalKinds.Model("m1"))
            .ShouldBe("9acad4204f37e429496ab41b50052d6f0a76e22bc7bbff0dde860c747b4b0461"); // v1|copilot|s1|session-total:model:m1
    }

    [Fact]
    public void ContributionId_FileKeyOfNamedFile_IsSha256OfRelativeName() =>
        ContributionId.FileKey("subagents/agent-1.jsonl")
            .ShouldBe("c49ab6d372f7feba81213044a8e54af317bf16e922da779e92857678d48009c3");

    [Fact]
    public void ContributionId_SameSliceTwice_SameId() =>
        ContributionId.ForSlice("claude", "s1", ContributionId.MainFileKey, s_day, "m1")
            .ShouldBe(ContributionId.ForSlice("claude", "s1", ContributionId.MainFileKey, s_day, "m1"));

    [Fact]
    public void ContributionId_DifferentFileDayOrModel_DifferentId()
    {
        var ids = new[]
        {
            ContributionId.ForSlice("claude", "s1", ContributionId.MainFileKey, s_day, "m1"),
            ContributionId.ForSlice("claude", "s1", ContributionId.FileKey("subagents/agent-1.jsonl"), s_day, "m1"),
            ContributionId.ForSlice("claude", "s1", ContributionId.MainFileKey, s_day.AddDays(1), "m1"),
            ContributionId.ForSlice("claude", "s1", ContributionId.MainFileKey, s_day, "m2"),
            ContributionId.ForSlice("copilot", "s1", ContributionId.MainFileKey, s_day, "m1"),
            ContributionId.ForSlice("claude", "s2", ContributionId.MainFileKey, s_day, "m1"),
        };

        ids.Distinct().Count().ShouldBe(ids.Length);
    }

    [Fact]
    public void ContributionId_ModellessSlice_DistinctFromModelSlices()
    {
        var modelless = ContributionId.ForSlice("claude", "s1", ContributionId.MainFileKey, s_day, null);

        modelless.ShouldNotBe(ContributionId.ForSlice("claude", "s1", ContributionId.MainFileKey, s_day, "m1"));
        modelless.ShouldBe(ContributionId.ForSlice("claude", "s1", ContributionId.MainFileKey, s_day, null));
    }

    [Fact]
    public void ContributionId_SessionTotal_DistinctFromEverySlice()
    {
        var total = ContributionId.ForSessionTotal("copilot", "s1", SessionTotalKinds.PremiumRequests);

        total.ShouldNotBe(ContributionId.ForSessionTotal("copilot", "s1", SessionTotalKinds.NanoAiu));
        total.ShouldNotBe(ContributionId.ForSlice("copilot", "s1", ContributionId.MainFileKey, s_day, null));
        total.ShouldNotBe(ContributionId.ForSlice("copilot", "s1", SessionTotalKinds.PremiumRequests, s_day, null));
    }

    [Fact]
    public void ContributionId_SessionTotalPerModel_DistinctPerModel() =>
        ContributionId.ForSessionTotal("copilot", "s1", SessionTotalKinds.Model("m1"))
            .ShouldNotBe(ContributionId.ForSessionTotal("copilot", "s1", SessionTotalKinds.Model("m2")));

    [Fact]
    public void ContributionId_HoldsNoPathOrFileName()
    {
        const string FileName = "agent-secret-name.jsonl";
        var fileKey = ContributionId.FileKey(FileName);
        var id = ContributionId.ForSlice("claude", "s1", fileKey, s_day, "m1");

        fileKey.ShouldNotContain("secret");
        Regex.IsMatch(fileKey, "^[0-9a-f]{64}$").ShouldBeTrue();
        Regex.IsMatch(id, "^[0-9a-f]{64}$").ShouldBeTrue();
        ContributionId.FileKey(null).ShouldBe("main");
    }
}
