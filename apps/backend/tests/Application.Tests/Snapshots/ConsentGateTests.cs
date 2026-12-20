using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.Snapshots;

public sealed class ConsentGateTests
{
    [Theory]
    [InlineData(ConsentKinds.UsageHistory)]
    [InlineData(ConsentKinds.AgentNames)]
    [InlineData("unknown-kind")]
    public void NoConsentGate_IsGiven_FalseForEveryKind(string kind) =>
        new NoConsentGate().IsGiven(kind).ShouldBeFalse();
}
