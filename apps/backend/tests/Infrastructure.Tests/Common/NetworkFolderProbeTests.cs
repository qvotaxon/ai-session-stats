using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.Versioning;
using SessionInsights.Infrastructure.Common;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Common;

/// <summary>
/// The network check of the data root (issue #635): the name rule as a pure rule, and the native calls on a real disk, Windows only.
/// No test maps a drive letter or creates a share; a mapped drive letter is checked by hand.
/// </summary>
public sealed class NetworkFolderProbeTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "si-network-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> links = [];

    public void Dispose()
    {
        foreach (var link in links)
        {
            if (new DirectoryInfo(link).LinkTarget is not null)
            {
                Directory.Delete(link); // the link only; never its target
            }
        }

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData(@"\\server\share", true)]
    [InlineData(@"\\server\share\data", true)]
    [InlineData("//server/share/data", true)]
    [InlineData(@"\/server\share", true)]
    [InlineData(@"\\?\UNC\server\share", true)]
    [InlineData(@"\\.\unc\server\share", true)]
    [InlineData(@"\??\Unc\server\share", true)]
    [InlineData("//?/UNC/server/share", true)]
    [InlineData(@"\\?\C:\data", false)]
    [InlineData(@"\\?\Volume{00000000-0000-0000-0000-000000000000}\data", false)]
    [InlineData(@"\\.\pipe\name", false)]
    [InlineData(@"\??\C:\data", false)]
    [InlineData(@"C:\data", false)]
    [InlineData(@"data\folder", false)]
    [InlineData(@"\data", false)]
    [InlineData(@"\\", false)]
    [InlineData("", false)]
    public void IsNetworkName_PathText_OnlyUncNamesAreNetwork(string path, bool expected) =>
        NetworkFolderProbe.IsNetworkName(path).ShouldBe(expected);

    [Fact]
    public void IsNetwork_UncPath_TrueFromTheNameAlone() =>
        NetworkFolderProbe.IsNetwork(@"\\no-such-host.invalid\share\data").ShouldBeTrue();

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void IsNetwork_NoPath_False(string path) => NetworkFolderProbe.IsNetwork(path).ShouldBeFalse();

    [Fact]
    public void IsNetwork_LocalFolderAndMissingChild_False()
    {
        RequireWindows();

        NetworkFolderProbe.IsNetwork(root).ShouldBeFalse();
        NetworkFolderProbe.IsNetwork(Path.Combine(root, "not", "yet")).ShouldBeFalse();
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void FinalPathOfNearest_JunctionAndMissingChild_ResolvesToTheTarget()
    {
        RequireWindows();
        var target = Path.Combine(root, "target-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(target);
        var link = Path.Combine(root, "junction");
        links.Add(link);
        Run("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"").ShouldBe(0, "the junction could not be made");

        // A link in a parent folder is followed, so a data root below a link is judged by where it really is.
        var final = NetworkFolderProbe.FinalPathOfNearest(Path.Combine(link, "not", "yet"));

        final.ShouldNotBeNull();
        final.ShouldStartWith(@"\\?\");
        final.ShouldEndWith(Path.GetFileName(target));
        NetworkFolderProbe.IsNetwork(link).ShouldBeFalse();
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void FinalPathOfNearest_OwnMachineShare_IsAUncName()
    {
        RequireWindows();
        var share = OwnMachineShare();

        // The link test below needs a privilege; this one shows the form of the final path for anything that resolves to a share.
        NetworkFolderProbe.FinalPathOfNearest(Path.Combine(share, "not", "yet")).ShouldNotBeNull().ShouldStartWith(@"\\?\UNC\");
    }

    [Fact]
    public void IsNetwork_DirectoryLinkToOwnMachineShare_True()
    {
        RequireWindows();
        var share = OwnMachineShare();
        var link = Path.Combine(root, "to-share");
        try
        {
            Directory.CreateSymbolicLink(link, share);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Skip("A directory symbolic link cannot be made without the privilege for it.");
        }

        links.Add(link);

        NetworkFolderProbe.IsNetwork(link).ShouldBeTrue();
        NetworkFolderProbe.IsNetwork(Path.Combine(link, "not", "yet")).ShouldBeTrue();
    }

    /// <summary>The temp folder of the test as seen through the administrative share of this machine, which exists without setup.</summary>
    private string OwnMachineShare()
    {
        var drive = Path.GetPathRoot(root)!;
        var share = $@"\\localhost\{drive[0]}$\{root[drive.Length..]}";
        Assert.SkipUnless(Directory.Exists(share), "The administrative share of this machine cannot be opened.");
        return share;
    }

    private void RequireWindows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows drive types, links and final paths only.");
        Directory.CreateDirectory(root);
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
}
