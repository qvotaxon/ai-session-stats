using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Claims;
using System.Security.Principal;
using System.Text;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Common;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Common;

/// <summary>
/// The own-folder probe on a real disk, Windows only (issue #511). Folders are made under the temp folder, which must resolve under
/// the profile of the token (assumption A-3); the tests that need a link make a junction there, and every one is removed again.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class OwnFolderProbeDiskTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "si-ownfolder-" + Guid.NewGuid().ToString("N"));
    private readonly System.Collections.Generic.List<string> junctions = [];
    private string? subst;

    public OwnFolderProbeDiskTests()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows owners, links and volumes only.");
        Directory.CreateDirectory(root);
    }

    public void Dispose()
    {
        if (subst is not null)
        {
            Run("subst", subst + " /D");
        }

        foreach (var junction in junctions.Where(Directory.Exists))
        {
            Directory.Delete(junction); // a junction only; never its target
        }

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static int Run(string file, string arguments)
    {
        var start = new ProcessStartInfo(file, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        using var process = Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode;
    }

    private string Junction(string name, string target)
    {
        var link = Path.Combine(root, name);
        junctions.Add(link);
        Run("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"").ShouldBe(0, "the junction could not be made");
        return link;
    }

    [Fact]
    public void OwnFolderProbe_TempFolder_OwnOrAdministratorsUnderProfile() =>
        OwnFolderProbe.Check(root).ShouldBe(OwnFolderResult.Own);

    [Fact]
    public void OwnFolderProbe_MissingFolderBelowTemp_Missing() =>
        OwnFolderProbe.Check(Path.Combine(root, "not", "yet")).ShouldBe(OwnFolderResult.Missing);

    [Fact]
    public void OwnFolderProbe_SystemDirectory_OutsideProfileAndOtherOwner() =>
        OwnFolderProbe.Check(Environment.SystemDirectory).ShouldBe(OwnFolderResult.OtherOwner);

    [Fact]
    public void OwnFolderProbe_JunctionInProfileToSystemDirectory_OutsideProfile()
    {
        var link = Junction("to-system", Environment.SystemDirectory);

        OwnFolderProbe.Check(link).ShouldNotBe(OwnFolderResult.Own);
        OwnFolderProbe.Check(Path.Combine(link, "drivers")).ShouldNotBe(OwnFolderResult.Own);
    }

    [Fact]
    public void OwnFolderProbe_JunctionInProfileToSystemDirectory_OwnerIsTargetOwner()
    {
        var link = Junction("owner-of-target", Environment.SystemDirectory);

        // The link is owned by this user and sits in the profile; the folder it points at is owned by the system.
        OwnFolderProbe.Check(link).ShouldBe(OwnFolderProbe.Check(Environment.SystemDirectory));
        OwnFolderProbe.Check(link).ShouldBe(OwnFolderResult.OtherOwner);
    }

    [Fact]
    public void OwnFolderProbe_JunctionToUnreadableFolder_NotMissing()
    {
        var unreadable = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!, "System Volume Information");
        Assert.SkipUnless(Directory.Exists(unreadable) && !CanList(unreadable), "No folder this process cannot open was found.");
        var link = Junction("to-unreadable", unreadable);

        var result = OwnFolderProbe.Check(link);

        result.ShouldNotBe(OwnFolderResult.Missing);
        result.ShouldBe(OwnFolderResult.NotLocal);
    }

    [Fact]
    public void OwnFolderProbe_MissingBelowDanglingJunction_Refused()
    {
        var target = Path.Combine(root, "gone");
        Directory.CreateDirectory(target);
        var link = Junction("dangling", target);
        Directory.Delete(target);

        var result = OwnFolderProbe.Check(Path.Combine(link, "child"));

        result.ShouldBe(OwnFolderResult.NotLocal);
        OwnFolderProbe.Check(link).ShouldBe(OwnFolderResult.NotLocal);
    }

    [Fact]
    public void OwnFolderProbe_SubstDriveToOtherFolder_ResolvesToTarget()
    {
        var letter = "ZYXWVUTSRQ".Select(c => c + ":").FirstOrDefault(d => !Directory.Exists(d + @"\"));
        Assert.SkipUnless(letter is not null, "No free drive letter.");
        Run("subst", $"{letter} \"{Environment.SystemDirectory}\"").ShouldBe(0);
        subst = letter;

        // The drive letter points at the system directory, so the answer is the system directory's, not the temp folder's.
        OwnFolderProbe.Check(letter + @"\").ShouldBe(OwnFolderResult.OtherOwner);
    }

    [Fact]
    public void OwnFolderProbe_ShortNameOfTemp_Own()
    {
        var longName = Path.Combine(root, "a folder with a long name");
        Directory.CreateDirectory(longName);
        var buffer = new StringBuilder(512);
        GetShortPathNameW(longName, buffer, buffer.Capacity).ShouldBeGreaterThan(0u);
        var shortName = buffer.ToString();

        OwnFolderProbe.Check(shortName).ShouldBe(OwnFolderResult.Own);
    }

    [Fact]
    public void OwnFolder_UserProfileVariableSpoofed_Ignored()
    {
        var before = Environment.GetEnvironmentVariable("USERPROFILE");
        try
        {
            Environment.SetEnvironmentVariable("USERPROFILE", Environment.SystemDirectory);

            OwnFolderProbe.Check(root).ShouldBe(OwnFolderResult.Own);
        }
        finally
        {
            Environment.SetEnvironmentVariable("USERPROFILE", before);
        }
    }

    [Fact]
    public void OwnFolderProbe_DenyOnlyAdministrators_Detected()
    {
        using var identity = WindowsIdentity.GetCurrent();
        Assert.SkipUnless(
            identity.Claims.Any(c => c.Type == ClaimTypes.DenyOnlySid && c.Value == OwnFolderRules.AdministratorsSid),
            "The token has no deny-only Administrators SID: it is not an administrator, or it is elevated.");

        OwnFolderRules.HoldsAdministrators(identity.Claims).ShouldBeTrue();
        new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator).ShouldBeFalse(); // why IsInRole is not used
    }

    private static bool CanList(string folder)
    {
        try
        {
            _ = Directory.EnumerateFileSystemEntries(folder).FirstOrDefault();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint GetShortPathNameW(string longPath, StringBuilder shortPath, int bufferLength);
}
