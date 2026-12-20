using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.Snapshots;

public sealed class SliceHarnessTests
{
    [Fact]
    public void HarnessFields_MixedVersionsInSlice_VersionNullEvidenceStrongest()
    {
        var harness = new SliceHarness();
        harness.Add("1.0.0", HarnessEvidenceLevel.Invocation);
        harness.Add("1.1.0", HarnessEvidenceLevel.Activation);
        harness.Add("1.0.0", HarnessEvidenceLevel.None);

        harness.Version.ShouldBeNull();
        harness.Evidence.ShouldBe(HarnessEvidenceLevel.Activation);
    }

    [Fact]
    public void HarnessFields_UnattributedEventInSlice_VersionNull()
    {
        var harness = new SliceHarness();
        harness.Add("1.0.0", HarnessEvidenceLevel.Invocation);
        harness.Add(null, HarnessEvidenceLevel.None);
        harness.Add("1.0.0", HarnessEvidenceLevel.None);

        harness.Version.ShouldBeNull();
        harness.Evidence.ShouldBe(HarnessEvidenceLevel.Invocation);
    }

    [Fact]
    public void HarnessFields_UnattributedFirstEvent_VersionNull()
    {
        var harness = new SliceHarness();
        harness.Add(null, HarnessEvidenceLevel.None);
        harness.Add("1.0.0", HarnessEvidenceLevel.None);

        harness.Version.ShouldBeNull();
    }

    [Fact]
    public void HarnessFields_AllEventsSameVersion_VersionSet()
    {
        var harness = new SliceHarness();
        harness.Add("1.0.0", HarnessEvidenceLevel.None);
        harness.Add("1.0.0", HarnessEvidenceLevel.Invocation);

        harness.Version.ShouldBe("1.0.0");
        harness.Evidence.ShouldBe(HarnessEvidenceLevel.Invocation);
    }

    [Fact]
    public void HarnessFields_EvidenceNone_VersionNull()
    {
        // ADR-0008 record schema: `none` always carries null, even when every event has the same attributed version.
        var harness = new SliceHarness();
        harness.Add("1.0.0", HarnessEvidenceLevel.None);
        harness.Add("1.0.0", HarnessEvidenceLevel.None);

        harness.Evidence.ShouldBe(HarnessEvidenceLevel.None);
        harness.Version.ShouldBeNull();
    }

    [Fact]
    public void HarnessFields_NoEvents_VersionNullEvidenceNone()
    {
        var harness = new SliceHarness();

        harness.Version.ShouldBeNull();
        harness.Evidence.ShouldBe(HarnessEvidenceLevel.None);
    }
}
