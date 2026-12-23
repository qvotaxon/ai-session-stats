using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Common;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Common;

/// <summary>
/// The own-folder inspection (issue #657): the result of the check plus the final path of the folder itself, which only the confirmation hash uses.
/// The pure tests use a made-up volume and user; the disk tests run on Windows only.
/// </summary>
public sealed class OwnFolderInspectionTests
{
    private const string Profile = @"\\?\Volume{00000000-0000-0000-0000-000000000001}\Users\example-user";
    private const string Folder = Profile + @"\.claude";
    private const string User = "S-1-5-21-1-2-3-1001";
    private const string Other = "S-1-5-21-1-2-3-2002";

    private static OwnFolderObservation Opened(string path, string owner = User, bool localFixed = true) =>
        new(OwnFolderEntry.Opened, path, localFixed, owner);

    private static OwnFolderInspection Inspect(OwnFolderObservation observation, string? profile = Profile) =>
        OwnFolderInspection.From(observation, profile, OwnFolderRules.Classify(observation, profile, User, false));

    [Fact]
    public void Inspection_OpenedOwn_HasTheFinalPath()
    {
        var inspection = Inspect(Opened(Folder));

        inspection.Kind.ShouldBe(OwnFolderResult.Own);
        inspection.FinalPath.ShouldBe(Folder);
        inspection.ProfileUnresolved.ShouldBeFalse();
    }

    [Fact]
    public void Inspection_ToString_HasNoPath()
    {
        var text = Inspect(Opened(Folder)).ToString();

        text.ShouldNotContain("Volume");
        text.ShouldNotContain("example-user");
        text.ShouldNotContain(".claude");
    }

    [Fact]
    public void Inspect_ProfileUnresolved_NotLocalAndNoFinalPath()
    {
        var inspection = Inspect(Opened(Folder), profile: null);

        inspection.Kind.ShouldBe(OwnFolderResult.NotLocal);
        inspection.FinalPath.ShouldBeNull();
        inspection.ProfileUnresolved.ShouldBeTrue();
    }

    [Fact]
    public void Inspect_MissingBelowOtherOwnerAncestor_OtherOwnerAndNoFinalPath()
    {
        var observation = new OwnFolderObservation(OwnFolderEntry.NoEntry, FirstExistingAncestor: Opened(Profile + @"\shared", Other));

        var inspection = Inspect(observation);

        inspection.Kind.ShouldBe(OwnFolderResult.OtherOwner);
        inspection.FinalPath.ShouldBeNull();
    }

    [Fact]
    public void Inspect_MissingBelowOwnAncestor_MissingAndNoFinalPath()
    {
        var observation = new OwnFolderObservation(OwnFolderEntry.NoEntry, FirstExistingAncestor: Opened(Profile));

        var inspection = Inspect(observation);

        inspection.Kind.ShouldBe(OwnFolderResult.Missing);
        inspection.FinalPath.ShouldBeNull();
    }

    [Fact]
    public void Inspect_OpenedOnAVolumeThatIsNotLocalFixed_NotLocalAndNoFinalPath()
    {
        var inspection = Inspect(Opened(Folder, localFixed: false));

        inspection.Kind.ShouldBe(OwnFolderResult.NotLocal);
        inspection.FinalPath.ShouldBeNull();
    }

    [Fact]
    public void Inspect_OpenedOtherOwner_KeepsTheFinalPath()
    {
        var inspection = Inspect(Opened(Folder, Other));

        inspection.Kind.ShouldBe(OwnFolderResult.OtherOwner);
        inspection.FinalPath.ShouldBe(Folder);
    }
}

/// <summary>The inspection of real folders, Windows only. Folders are made under the temp folder, which must resolve under the profile of the token.</summary>
[SupportedOSPlatform("windows")]
public sealed class OwnFolderInspectionDiskTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "si-inspect-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> junctions = [];

    public OwnFolderInspectionDiskTests()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows owners, links and volumes only.");
        Directory.CreateDirectory(root);
    }

    public void Dispose()
    {
        foreach (var junction in junctions.Where(Directory.Exists))
        {
            Directory.Delete(junction); // a junction only; never its target
        }

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private string Junction(string name, string target)
    {
        var link = Path.Combine(root, name);
        junctions.Add(link);
        var start = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        process.ExitCode.ShouldBe(0, "the junction could not be made");
        return link;
    }

    [Fact]
    public void Inspect_OwnTempFolder_SameResultAsCheckAndAGuidFinalPath()
    {
        var inspection = OwnFolderProbe.Inspect(root);

        inspection.Kind.ShouldBe(OwnFolderProbe.Check(root));
        inspection.Kind.ShouldBe(OwnFolderResult.Own);
        inspection.FinalPath.ShouldNotBeNull();
        inspection.FinalPath.ShouldStartWith(@"\\?\Volume{");
    }

    [Fact]
    public void Inspect_SameFolderTwice_SameFinalPath() =>
        OwnFolderProbe.Inspect(root).FinalPath.ShouldBe(OwnFolderProbe.Inspect(root).FinalPath);

    [Fact]
    public void Inspect_JunctionToFolder_FinalPathIsTheTarget()
    {
        var target = Path.Combine(root, "target");
        Directory.CreateDirectory(target);
        var link = Junction("link", target);

        OwnFolderProbe.Inspect(link).FinalPath.ShouldBe(OwnFolderProbe.Inspect(target).FinalPath);
    }

    [Fact]
    public void Inspect_MissingFolder_NoFinalPath()
    {
        var inspection = OwnFolderProbe.Inspect(Path.Combine(root, "not", "yet"));

        inspection.Kind.ShouldBe(OwnFolderResult.Missing);
        inspection.FinalPath.ShouldBeNull();
    }

    [Fact]
    public void Inspect_NetworkName_NotLocalAndNoFinalPath()
    {
        var inspection = OwnFolderProbe.Inspect(@"\\example-server\share\folder");

        inspection.Kind.ShouldBe(OwnFolderResult.NotLocal);
        inspection.FinalPath.ShouldBeNull();
    }
}
