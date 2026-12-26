using System.Collections.Generic;
using System.Security.Claims;
using SessionInsights.Application.Common;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.Common;

/// <summary>The pure rules of the own-folder check (issue #511): input rules and the table of owners and places.</summary>
public sealed class OwnFolderRulesTests
{
    private const string Volume = @"\\?\Volume{11111111-2222-3333-4444-555555555555}";
    private const string Profile = Volume + @"\Users\me";
    private const string Me = "S-1-5-21-1-2-3-1001";
    private const string Someone = "S-1-5-21-1-2-3-1002";
    private const string System = "S-1-5-18";

    private static OwnFolderObservation Opened(string finalPath, string? owner, bool localFixed = true) =>
        new(OwnFolderEntry.Opened, finalPath, localFixed, owner);

    private static OwnFolderResult Classify(OwnFolderObservation folder, bool administrators = false, string? profile = Profile) =>
        OwnFolderRules.Classify(folder, profile, Me, administrators);

    [Fact]
    public void OwnFolder_InsideProfileOwnedByUser_Own() =>
        Classify(Opened(Profile + @"\.claude", Me)).ShouldBe(OwnFolderResult.Own);

    [Theory]
    [InlineData(ClaimTypes.GroupSid)]
    [InlineData(ClaimTypes.DenyOnlySid)]
    public void OwnFolder_AdministratorsOwnerTokenHasAdministrators_Own(string claimType)
    {
        var administrators = OwnFolderRules.HoldsAdministrators([new Claim(claimType, OwnFolderRules.AdministratorsSid)]);

        administrators.ShouldBeTrue();
        Classify(Opened(Profile + @"\.claude", OwnFolderRules.AdministratorsSid), administrators).ShouldBe(OwnFolderResult.Own);
    }

    [Fact]
    public void OwnFolder_AdministratorsOwnerTokenWithoutAdministrators_OtherOwner()
    {
        var administrators = OwnFolderRules.HoldsAdministrators([new Claim(ClaimTypes.GroupSid, "S-1-5-32-545"), new Claim(ClaimTypes.Sid, Me)]);

        administrators.ShouldBeFalse();
        Classify(Opened(Profile + @"\.claude", OwnFolderRules.AdministratorsSid), administrators).ShouldBe(OwnFolderResult.OtherOwner);
    }

    [Fact]
    public void OwnFolder_OtherUserOwnerInsideProfile_OtherOwner() =>
        Classify(Opened(Profile + @"\.claude", Someone)).ShouldBe(OwnFolderResult.OtherOwner);

    [Fact]
    public void OwnFolder_OtherGroupOwner_OtherOwner() =>
        Classify(Opened(Profile + @"\.claude", "S-1-5-32-545")).ShouldBe(OwnFolderResult.OtherOwner);

    [Fact]
    public void OwnFolder_OwnerUnreadable_OwnerUnknown() =>
        Classify(Opened(Profile + @"\.claude", null)).ShouldBe(OwnFolderResult.OwnerUnknown);

    [Fact]
    public void OwnFolder_OutsideProfile_OutsideProfile() =>
        Classify(Opened(Volume + @"\Data\claude", Me)).ShouldBe(OwnFolderResult.OutsideProfile);

    [Fact]
    public void OwnFolder_OtherUsersProfileOwnedByThem_OtherOwner() =>
        Classify(Opened(Volume + @"\Users\other\.claude", Someone)).ShouldBe(OwnFolderResult.OtherOwner);

    [Fact]
    public void OwnFolder_ProfilePrefixLookalike_OutsideProfile() =>
        Classify(Opened(Volume + @"\Users\me2\.claude", Me)).ShouldBe(OwnFolderResult.OutsideProfile);

    [Fact]
    public void OwnFolder_DotDotEscape_OutsideProfile() =>
        Classify(Opened(Profile + @"\..\other\.claude", Me)).ShouldBe(OwnFolderResult.OutsideProfile);

    [Fact]
    public void OwnFolder_OtherVolumeSamePath_OutsideProfile() =>
        Classify(Opened(@"\\?\Volume{99999999-2222-3333-4444-555555555555}\Users\me\.claude", Me)).ShouldBe(OwnFolderResult.OutsideProfile);

    [Theory]
    [InlineData(@"projects")]
    [InlineData(@".\projects")]
    [InlineData(@"..\projects")]
    [InlineData(@"\Users\me")]
    [InlineData(@"C:projects")]
    [InlineData("")]
    public void OwnFolder_RelativePath_NotFullyQualified(string value) =>
        OwnFolderRules.CheckInput(value).ShouldBe(OwnFolderResult.NotFullyQualified);

    [Theory]
    [InlineData(@"\\?\C:\Users\me\.claude")]
    [InlineData(@"\\.\C:\Users\me\.claude")]
    [InlineData(@"\??\C:\Users\me\.claude")]
    [InlineData("//?/C:/Users/me/.claude")]
    [InlineData("//./C:/Users/me/.claude")]
    [InlineData(@"C:\Users\me\GLOBALROOT\Device\x")]
    [InlineData(@"\\?\GLOBALROOT\Device\HarddiskVolumeShadowCopy1\Users\me")]
    public void OwnFolder_DevicePath_NotFullyQualified(string value) =>
        OwnFolderRules.CheckInput(value).ShouldBe(OwnFolderResult.NotFullyQualified);

    [Theory]
    [InlineData(@"C:\Users\me\.claude:stream")]
    [InlineData(@"C:\Users\me\.claude::$DATA")]
    public void OwnFolder_AlternateStream_NotFullyQualified(string value) =>
        OwnFolderRules.CheckInput(value).ShouldBe(OwnFolderResult.NotFullyQualified);

    [Theory]
    [InlineData(@"\\server\share\claude")]
    [InlineData("//server/share/claude")]
    public void OwnFolder_NetworkPath_NotLocal(string value) =>
        OwnFolderRules.CheckInput(value).ShouldBe(OwnFolderResult.NotLocal);

    [Theory]
    [InlineData(@"C:\Users\me\.claude")]
    [InlineData("C:/Users/me/.claude")]
    [InlineData(@"d:\data\claude\projects")]
    [InlineData(@"C:\")]
    public void OwnFolder_FullDrivePath_PassesInputRules(string value) =>
        OwnFolderRules.CheckInput(value).ShouldBeNull();

    [Fact]
    public void OwnFolder_Missing_ParentInsideProfile_Missing()
    {
        var missing = new OwnFolderObservation(OwnFolderEntry.NoEntry, FirstExistingAncestor: Opened(Profile, Me));

        Classify(missing).ShouldBe(OwnFolderResult.Missing);
    }

    [Fact]
    public void OwnFolder_Missing_ParentOutsideProfile_NotMissing()
    {
        var missing = new OwnFolderObservation(OwnFolderEntry.NoEntry, FirstExistingAncestor: Opened(Volume + @"\Data", Me));

        Classify(missing).ShouldBe(OwnFolderResult.OutsideProfile);
    }

    [Fact]
    public void OwnFolder_MissingBelowReparseAncestor_NotLocal()
    {
        var missing = new OwnFolderObservation(
            OwnFolderEntry.NoEntry,
            FirstExistingAncestor: new OwnFolderObservation(OwnFolderEntry.ReparsePoint));

        Classify(missing).ShouldBe(OwnFolderResult.NotLocal);
    }

    [Fact]
    public void OwnFolder_MissingWithNoExistingAncestor_NotLocal() =>
        Classify(new OwnFolderObservation(OwnFolderEntry.NoEntry)).ShouldBe(OwnFolderResult.NotLocal);

    [Fact]
    public void OwnFolder_ExistingButUnopenable_NotLocal() =>
        Classify(new OwnFolderObservation(OwnFolderEntry.Unopenable)).ShouldBe(OwnFolderResult.NotLocal);

    [Fact]
    public void OwnFolder_NotLocalFixedVolume_NotLocal() =>
        Classify(Opened(Profile + @"\.claude", Me, localFixed: false)).ShouldBe(OwnFolderResult.NotLocal);

    [Fact]
    public void OwnFolder_FinalPathUnresolved_NotLocal() =>
        Classify(new OwnFolderObservation(OwnFolderEntry.Opened, null, true, Me)).ShouldBe(OwnFolderResult.NotLocal);

    [Fact]
    public void OwnFolder_ProfileUnresolvable_RefusedOrFlagged()
    {
        var result = Classify(Opened(Profile + @"\.claude", Me), profile: null);

        result.ShouldBe(OwnFolderResult.NotLocal);
        OwnFolderRules.AcceptedWhenConfigured(result).ShouldBeFalse();
        OwnFolderRules.RaisesFlag(result).ShouldBeTrue();
    }

    [Fact]
    public void OwnFolder_RelocatedOwnFolderOutsideProfile_OutsideProfileOwnedByUser()
    {
        var result = Classify(Opened(Volume + @"\Data\claude", Me));

        result.ShouldBe(OwnFolderResult.OutsideProfile);
        OwnFolderRules.AcceptedWhenConfigured(result).ShouldBeFalse();
        OwnFolderRules.RaisesFlag(result).ShouldBeFalse();
    }

    [Theory]
    [InlineData(OwnFolderResult.Own, true, false)]
    [InlineData(OwnFolderResult.Missing, true, false)]
    [InlineData(OwnFolderResult.OutsideProfile, false, false)]
    [InlineData(OwnFolderResult.NotFullyQualified, false, true)]
    [InlineData(OwnFolderResult.NotLocal, false, true)]
    [InlineData(OwnFolderResult.OtherOwner, false, true)]
    [InlineData(OwnFolderResult.OwnerUnknown, false, true)]
    public void OwnFolder_EveryResult_HasOneConfiguredAndOneFlagOutcome(OwnFolderResult result, bool accepted, bool flag)
    {
        OwnFolderRules.AcceptedWhenConfigured(result).ShouldBe(accepted);
        OwnFolderRules.RaisesFlag(result).ShouldBe(flag);
    }

    [Theory]
    [InlineData(OwnFolderResult.Own, true)]
    [InlineData(OwnFolderResult.Missing, true)]
    [InlineData(OwnFolderResult.OutsideProfile, true)]
    [InlineData(OwnFolderResult.OtherOwner, false)]
    [InlineData(OwnFolderResult.OwnerUnknown, false)]
    [InlineData(OwnFolderResult.NotLocal, false)]
    [InlineData(OwnFolderResult.NotFullyQualified, false)]
    public void AcceptedWhenInherited_EachResult(OwnFolderResult result, bool accepted) =>
        OwnFolderRules.AcceptedWhenInherited(result).ShouldBe(accepted);

    [Theory]
    [InlineData(OwnFolderResult.Own)]
    [InlineData(OwnFolderResult.Missing)]
    [InlineData(OwnFolderResult.OutsideProfile)]
    [InlineData(OwnFolderResult.OtherOwner)]
    [InlineData(OwnFolderResult.OwnerUnknown)]
    [InlineData(OwnFolderResult.NotLocal)]
    [InlineData(OwnFolderResult.NotFullyQualified)]
    public void AcceptedWhenInherited_EqualsNotRaisesFlag(OwnFolderResult result) =>
        OwnFolderRules.AcceptedWhenInherited(result).ShouldBe(!OwnFolderRules.RaisesFlag(result));

    [Fact]
    public void OwnFolder_SystemOwnerOutsideProfile_OtherOwner() =>
        Classify(Opened(Volume + @"\Windows", System)).ShouldBe(OwnFolderResult.OtherOwner);

    [Fact]
    public void OwnFolder_AdministratorsOwnerOutsideProfile_OtherOwner() =>
        Classify(Opened(Volume + @"\Data\claude", OwnFolderRules.AdministratorsSid), administrators: true).ShouldBe(OwnFolderResult.OtherOwner);

    [Fact]
    public void OwnFolder_OwnerUnreadableOutsideProfile_OwnerUnknown() =>
        Classify(Opened(Volume + @"\Data\claude", null)).ShouldBe(OwnFolderResult.OwnerUnknown);

    [Fact]
    public void OwnFolder_HoldsAdministrators_IgnoresOtherClaimsWithTheSameSid()
    {
        IEnumerable<Claim> claims = [new Claim(ClaimTypes.Name, OwnFolderRules.AdministratorsSid), new Claim(ClaimTypes.Sid, OwnFolderRules.AdministratorsSid)];

        OwnFolderRules.HoldsAdministrators(claims).ShouldBeFalse();
    }

    private static OwnFolderObservation MissingBelow(OwnFolderObservation ancestor) =>
        new(OwnFolderEntry.NoEntry, FirstExistingAncestor: ancestor);

    [Theory]
    [InlineData(System)]
    [InlineData(OwnFolderRules.AdministratorsSid)]
    [InlineData(Someone)]
    public void OwnFolder_MissingDirectlyInOwnProfile_MissingWhoeverOwnsTheProfile(string profileOwner) =>
        Classify(MissingBelow(Opened(Profile, profileOwner))).ShouldBe(OwnFolderResult.Missing);

    [Theory]
    [InlineData(System)]
    [InlineData(Someone)]
    public void OwnFolder_MissingBelowFolderOfSomeoneElseInProfile_OtherOwner(string owner) =>
        Classify(MissingBelow(Opened(Profile + @"\tools", owner))).ShouldBe(OwnFolderResult.OtherOwner);

    [Fact]
    public void OwnFolder_MissingInOtherUsersProfile_OtherOwner() =>
        Classify(MissingBelow(Opened(Volume + @"\Users\other", Someone))).ShouldBe(OwnFolderResult.OtherOwner);

    [Fact]
    public void OwnFolder_MissingInProfileWithUnreadableOwner_OwnerUnknown() =>
        Classify(MissingBelow(Opened(Profile, null))).ShouldBe(OwnFolderResult.OwnerUnknown);

    [Fact]
    public void OwnFolder_MissingInProfileNotOnLocalFixedDrive_NotLocal() =>
        Classify(MissingBelow(Opened(Profile, System, localFixed: false))).ShouldBe(OwnFolderResult.NotLocal);

    [Theory]
    [InlineData(System)]
    [InlineData(Someone)]
    public void OwnFolder_ExistingFolderOfSomeoneElseInProfile_OtherOwner(string owner) =>
        Classify(Opened(Profile + @"\.claude", owner)).ShouldBe(OwnFolderResult.OtherOwner);
}
