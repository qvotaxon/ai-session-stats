using System;
using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.Snapshots;

public sealed class ContributionRecordTests
{
    private static ContributionRecord Row(string? sessionTotalKind, string? model = null) => new()
    {
        ContributionId = "id",
        Source = "copilot",
        SessionId = "s1",
        Day = new DateOnly(2026, 12, 20),
        Model = model,
        SessionTotalKind = sessionTotalKind,
        ProjectHash = "p",
        SaltId = "salt",
        ReadKind = ReadKind.Complete,
        SchemaVersion = 1,
    };

    [Fact]
    public void ContributionRecord_Slice_IsNotASessionTotal()
    {
        Row(null).IsSessionTotal.ShouldBeFalse();
        Row(null, model: "m1").IsSessionTotal.ShouldBeFalse();
    }

    [Fact]
    public void ContributionRecord_PerModelTotal_IsDistinctFromModelSlice()
    {
        // Same source, session, day and model: only the kind tells the two apart.
        var total = Row(SessionTotalKinds.Model("m1"), model: "m1");
        var slice = Row(null, model: "m1");

        total.IsSessionTotal.ShouldBeTrue();
        slice.IsSessionTotal.ShouldBeFalse();
    }
}
