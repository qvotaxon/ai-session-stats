using System.Linq;
using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.Snapshots;

public sealed class NameRecordTests
{
    [Fact]
    public void NameRecord_HasOnlySliceIdKindNameAndCount() =>
        typeof(NameRecord).GetProperties().Select(p => p.Name).Where(n => n != "EqualityContract").Order()
            .ShouldBe(["ContributionId", "Count", "Kind", "Name"]);

    [Fact]
    public void ContributionRecord_HoldsNoNameAndNoAgentInvocations() =>
        typeof(ContributionRecord).GetProperties().Select(p => p.Name)
            .ShouldNotContain(n => n.Contains("Name") || n == "AgentInvocations" || n.Contains("Coverage"));
}
