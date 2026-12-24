using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Sessions;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests;

/// <summary>Which entries below a session folder are read (#659). The own-folder check is a fake, so the rules run on every platform.</summary>
public sealed class SessionLinkGuardTests
{
    private static readonly string Base = Path.Combine(Path.GetTempPath(), "guard");
    private readonly MockFileSystem fs = new();
    private readonly List<string> checkedPaths = [];
    private OwnFolderResult result = OwnFolderResult.Own;
    private string? mappedRoot;

    private SessionLinkGuard Guard() => new(
        fs,
        path =>
        {
            checkedPaths.Add(path);
            return result;
        },
        root => root == mappedRoot);

    private string Folder(string name)
    {
        var path = Path.Combine(Base, name);
        fs.Directory.CreateDirectory(path);
        return path;
    }

    private string Link(string name, string target)
    {
        fs.Directory.CreateDirectory(Base);
        var path = Path.Combine(Base, name);
        fs.Directory.CreateSymbolicLink(path, target);
        return path;
    }

    [Fact]
    public void Allows_OrdinaryFolder_WithoutAnOwnFolderCheck()
    {
        Guard().Allows(Folder("plain")).ShouldBeTrue();

        checkedPaths.ShouldBeEmpty();
    }

    [Fact]
    public void Allows_MissingEntry_WithoutAnOwnFolderCheck()
    {
        Guard().Allows(Path.Combine(Base, "nothing")).ShouldBeTrue();

        checkedPaths.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(OwnFolderResult.Own, true)]
    [InlineData(OwnFolderResult.OutsideProfile, true)]
    [InlineData(OwnFolderResult.OtherOwner, false)]
    [InlineData(OwnFolderResult.OwnerUnknown, false)]
    [InlineData(OwnFolderResult.NotLocal, false)]
    public void Allows_Link_FollowsTheOwnFolderRules(OwnFolderResult found, bool allowed)
    {
        result = found;
        var link = Link("link", Folder("target"));

        Guard().Allows(link).ShouldBe(allowed);

        checkedPaths.ShouldBe([link]);
    }

    [Fact]
    public void Allows_LinkToNetworkName_RefusedWithoutOpeningIt()
    {
        var link = Link("to-share", @"\\server\share\folder");

        Guard().Allows(link).ShouldBeFalse();

        checkedPaths.ShouldBeEmpty();
    }

    [Fact]
    public void Allows_ChainEndingOnTheNetwork_RefusedWithoutOpeningIt()
    {
        var second = Link("second", @"\\server\share\folder");
        var first = Link("first", second);

        Guard().Allows(first).ShouldBeFalse();

        checkedPaths.ShouldBeEmpty();
    }

    [Fact]
    public void Allows_LinkThroughALinkedParentToTheNetwork_RefusedWithoutOpeningIt()
    {
        var parent = Link("parent", @"\\server\share");
        var link = Link("through", Path.Combine(parent, "below"));

        Guard().Allows(link).ShouldBeFalse();

        checkedPaths.ShouldBeEmpty();
    }

    [Fact]
    public void Allows_LinkToMappedDrive_RefusedWithoutOpeningIt()
    {
        var target = Folder("on-drive");
        mappedRoot = fs.Path.GetPathRoot(target);
        var link = Link("to-drive", target);

        Guard().Allows(link).ShouldBeFalse();

        checkedPaths.ShouldBeEmpty();
    }

    // Target texts only: the file system is a mock and the own-folder check a fake, so nothing named here is ever opened.
    [Theory]
    [InlineData(@"\\?\GLOBALROOT\Device\Mup\server\share")]
    [InlineData(@"\\?\Global\UNC\server\share")]
    [InlineData(@"\\.\Global\UNC\server\share")]
    [InlineData(@"\??\GLOBALROOT\Device\Mup\server\share")]
    [InlineData(@"\\?\UNC\server\share")]
    [InlineData(@"\\?\pipe\name")]
    [InlineData(@"\\?\Volume{not-a-guid}\folder")]
    [InlineData(@"\\?\Volume{00000000-0000-0000-0000-000000000000}\..\GLOBALROOT\Device\Mup")]
    [InlineData(@"Volume{00000000-0000-0000-0000-000000000000}suffix\folder")]
    [InlineData(@"UNC\server\share")]
    [InlineData(@"GLOBALROOT\Device\Mup\server\share")]
    [InlineData(@"Global\UNC\server\share")]
    [InlineData(@"Device\Mup\server\share")]
    [InlineData(@"pipe\name")]
    public void Allows_LinkToDeviceName_RefusedWithoutOpeningIt(string target)
    {
        var link = Link("to-device", target);

        Guard().Allows(link).ShouldBeFalse();

        checkedPaths.ShouldBeEmpty();
    }

    private const string Volume = "Volume{00000000-0000-0000-0000-000000000000}";

    [Theory]
    [InlineData(@"\\?\" + Volume + @"\folder")]
    [InlineData(@"\??\" + Volume + @"\folder")]
    [InlineData(Volume + @"\folder")]
    public void Allows_LinkToAVolumeByGuid_JudgedByTheOwnFolderCheck(string target)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Volume names are Windows only.");
        var link = Link("to-volume", target);

        Guard().Allows(link).ShouldBeTrue();
        result = OwnFolderResult.OtherOwner;
        Guard().Allows(link).ShouldBeFalse();

        checkedPaths.ShouldBe([link, link]);
    }

    // A junction to a volume reads like a relative link. With an entry of that name beside the link, the text does not say which it is.
    [Fact]
    public void Allows_VolumeTextThatAlsoNamesAnEntryBesideTheLink_RefusedWithoutOpeningIt()
    {
        Folder(Volume);
        var link = Link("ambiguous", Volume);

        Guard().Allows(link).ShouldBeFalse();

        checkedPaths.ShouldBeEmpty();
    }

    [Fact]
    public void Allows_LinkThroughALinkOnAVolumeToTheNetwork_RefusedWithoutOpeningIt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Volume names are Windows only.");
        var onVolume = @"\\?\" + Volume + @"\share-link";
        fs.Directory.CreateDirectory(@"\\?\" + Volume + @"\");
        fs.Directory.CreateSymbolicLink(onVolume, @"\\server\share");
        var link = Link("via-volume", onVolume + @"\below");

        Guard().Allows(link).ShouldBeFalse();

        checkedPaths.ShouldBeEmpty();
    }

    [Fact]
    public void Allows_RootedTargetOfALinkOnAnotherDrive_FollowedOnTheDriveOfTheLink()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Drive letters are Windows only.");
        fs.Directory.CreateDirectory(@"D:\below");
        fs.Directory.CreateSymbolicLink(@"D:\folder", @"\\server\share");
        fs.Directory.CreateSymbolicLink(@"D:\below\link", @"\folder");

        Guard().Allows(@"D:\below\link").ShouldBeFalse();

        checkedPaths.ShouldBeEmpty();
    }

    [Fact]
    public void Allows_RelativeLinkToOwnFolder_Allowed()
    {
        Folder("beside");
        var link = Link("relative", "beside");

        Guard().Allows(link).ShouldBeTrue();

        checkedPaths.ShouldBe([link]);
    }

    [Fact]
    public void Allows_LinkWithADevicePrefixedDriveLetter_Allowed()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Drive letters are Windows only.");
        var link = Link("prefixed", @"\\?\" + Folder("prefixed-target"));

        Guard().Allows(link).ShouldBeTrue();

        checkedPaths.ShouldBe([link]);
    }

    [Fact]
    public void Allows_LinkLoop_Refused()
    {
        var link = Link("loop", Path.Combine(Base, "loop"));

        Guard().Allows(link).ShouldBeFalse();

        checkedPaths.ShouldBeEmpty();
    }
}
