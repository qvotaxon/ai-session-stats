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
        harness.Add("1.0.0", true);
        harness.Add("1.1.0", true);
        harness.Add("1.0.0", false);

        harness.Version.ShouldBeNull();
        harness.Used.ShouldBeTrue();
    }

    [Fact]
    public void HarnessFields_UnattributedEventInSlice_VersionNull()
    {
        var harness = new SliceHarness();
        harness.Add("1.0.0", true);
        harness.Add(null, false);
        harness.Add("1.0.0", false);

        harness.Version.ShouldBeNull();
        harness.Used.ShouldBeTrue();
    }

    [Fact]
    public void HarnessFields_UnattributedFirstEvent_VersionNull()
    {
        var harness = new SliceHarness();
        harness.Add(null, false);
        harness.Add("1.0.0", false);

        harness.Version.ShouldBeNull();
    }

    [Fact]
    public void HarnessFields_AllEventsSameVersion_VersionSet()
    {
        var harness = new SliceHarness();
        harness.Add("1.0.0", false);
        harness.Add("1.0.0", true);

        harness.Version.ShouldBe("1.0.0");
        harness.Used.ShouldBeTrue();
    }

    [Fact]
    public void HarnessFields_EvidenceNone_VersionNull()
    {
        // ADR-0008 record schema: `none` always carries null, even when every event has the same attributed version.
        var harness = new SliceHarness();
        harness.Add("1.0.0", false);
        harness.Add("1.0.0", false);

        harness.Used.ShouldBeFalse();
        harness.Version.ShouldBeNull();
    }

    [Fact]
    public void HarnessFields_NoEvents_VersionNullEvidenceNone()
    {
        var harness = new SliceHarness();

        harness.Version.ShouldBeNull();
        harness.Used.ShouldBeFalse();
    }
}
