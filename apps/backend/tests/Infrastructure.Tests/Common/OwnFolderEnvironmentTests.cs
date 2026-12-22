using System;
using System.IO;
using System.Runtime.Versioning;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Common;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Common;

/// <summary>
/// Changes a process-wide environment variable, so it runs alone: no other test class of this project runs at the same time as a
/// class in this collection, which keeps the spoofed value from reaching a test that reads the profile folder.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessEnvironmentCollection
{
    public const string Name = "ProcessEnvironment";
}

[Collection(ProcessEnvironmentCollection.Name)]
[SupportedOSPlatform("windows")]
public sealed class OwnFolderEnvironmentTests
{
    [Fact]
    public void OwnFolder_UserProfileVariableSpoofed_Ignored()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows owners and volumes only.");
        var root = Path.Combine(Path.GetTempPath(), "si-ownfolder-env-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var before = Environment.GetEnvironmentVariable("USERPROFILE");
        try
        {
            Environment.SetEnvironmentVariable("USERPROFILE", Environment.SystemDirectory);

            OwnFolderProbe.Check(root).ShouldBe(OwnFolderResult.Own);
        }
        finally
        {
            Environment.SetEnvironmentVariable("USERPROFILE", before);
            Directory.Delete(root, recursive: true);
        }
    }
}
