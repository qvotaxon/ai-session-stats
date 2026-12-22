using System;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.Snapshots;

/// <summary>
/// The source folder flags from the own-folder results of the resolved folders (issue #511, step 5). The classifier is a fake keyed by the
/// resolved path, so a test never depends on the inherited variables of the machine it runs on: where a test says "inherited", the
/// folder is resolved without a configured value and the fake answers for exactly that resolved path.
/// </summary>
public sealed class FolderFlagsTests
{
    private static FolderFlags Eval(SessionInsightsOptions options, Func<string, OwnFolderResult> classify) =>
        FolderFlags.Evaluate(options, _ => null, classify, _ => false);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FolderFlag_DataRootNetwork_FollowsTheLookupAskedForTheDataRootOnly(bool network)
    {
        var asked = new System.Collections.Generic.List<string>();

        var flags = FolderFlags.Evaluate(
            new SessionInsightsOptions { DataRoot = @"D:\data", ClaudeRoot = @"D:\claude" },
            _ => null,
            _ => OwnFolderResult.Own,
            path =>
            {
                asked.Add(path);
                return network;
            });

        flags.DataRootNetwork.ShouldBe(network);
        asked.ShouldBe([@"D:\data"]);
        flags.NeedsOwnSessionsConfirmation.ShouldBeFalse();
    }

    private static Func<string, OwnFolderResult> Only(string path, OwnFolderResult result) =>
        p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase) ? result : OwnFolderResult.Own;

    [Fact]
    public void FolderFlag_InheritedConfigDirUnderOwnProfile_NotRaised()
    {
        var options = new SessionInsightsOptions();

        var flags = Eval(options, _ => OwnFolderResult.Own);

        flags.NeedsOwnSessionsConfirmation.ShouldBeFalse();
        flags.ProcessUserDiffersFromSourceOwner.ShouldBeFalse();
        flags.RaisedSourceFlags.ShouldBeEmpty();
    }

    [Fact]
    public void FolderFlag_InheritedConfigDirOutsideProfile_Raised()
    {
        var options = new SessionInsightsOptions();

        var flags = Eval(options, Only(options.ResolveClaudeConfigDir(), OwnFolderResult.OtherOwner));

        flags.NeedsOwnSessionsConfirmation.ShouldBeTrue();
        flags.RaisedSourceFlags.ShouldBe([OwnFolderResult.OtherOwner]);
    }

    [Fact]
    public void FolderFlag_InheritedCopilotHomeOutsideProfile_Raised()
    {
        var options = new SessionInsightsOptions();

        var flags = Eval(options, Only(options.ResolveCopilotHome(), OwnFolderResult.NotLocal));

        flags.NeedsOwnSessionsConfirmation.ShouldBeTrue();
        flags.RaisedSourceFlags.ShouldBe([OwnFolderResult.NotLocal]);
    }

    [Fact]
    public void FolderFlag_ConfiguredFolderUnderOwnProfile_NotRaised()
    {
        var options = new SessionInsightsOptions { ClaudeRoot = @"C:\Users\me\x", CopilotHome = @"C:\Users\me\y" };

        var flags = Eval(options, _ => OwnFolderResult.Own);

        flags.NeedsOwnSessionsConfirmation.ShouldBeFalse();
        flags.SourceOrConfigFolderConfigured.ShouldBeTrue(); // informational only (Q-7)
    }

    [Fact]
    public void FolderFlag_OtherOwnerOnResolvedFolder_Raised()
    {
        var flags = Eval(new SessionInsightsOptions(), _ => OwnFolderResult.OtherOwner);

        flags.ProcessUserDiffersFromSourceOwner.ShouldBeTrue();
        flags.NeedsOwnSessionsConfirmation.ShouldBeTrue();
        flags.RaisedSourceFlags.ShouldBe([OwnFolderResult.OtherOwner]);
    }

    [Fact]
    public void FolderFlag_OwnerUnknown_Raised()
    {
        var flags = Eval(new SessionInsightsOptions(), _ => OwnFolderResult.OwnerUnknown);

        flags.ProcessUserDiffersFromSourceOwner.ShouldBeTrue();
        flags.NeedsOwnSessionsConfirmation.ShouldBeTrue();
    }

    [Fact]
    public void FolderFlag_NotLocalOrNotFullyQualified_RaisedWithoutOwnerFlag()
    {
        var flags = Eval(new SessionInsightsOptions(), _ => OwnFolderResult.NotLocal);

        flags.NeedsOwnSessionsConfirmation.ShouldBeTrue();
        flags.ProcessUserDiffersFromSourceOwner.ShouldBeFalse();
    }

    [Fact]
    public void FolderFlag_RelocatedOwnFolderOnLocalFixedDrive_NotRaised()
    {
        var flags = Eval(new SessionInsightsOptions(), _ => OwnFolderResult.OutsideProfile);

        flags.NeedsOwnSessionsConfirmation.ShouldBeFalse();
        flags.SourceFolderOutsideProfile.ShouldBeTrue();
        flags.RaisedSourceFlags.ShouldBeEmpty();
    }

    [Fact]
    public void FolderFlag_RelocatedFolderAdministratorsOwned_Raised()
    {
        // Outside the profile, an Administrators-owned folder is not the user's: the probe answers OtherOwner.
        var flags = Eval(new SessionInsightsOptions(), _ => OwnFolderResult.OtherOwner);

        flags.NeedsOwnSessionsConfirmation.ShouldBeTrue();
        flags.SourceFolderOutsideProfile.ShouldBeFalse();
    }

    [Fact]
    public void FolderFlag_AdministratorsOwnedDefaultUnderProfile_NotRaised()
    {
        // The probe answers Own for an Administrators-owned folder inside the profile while the token holds that group.
        Eval(new SessionInsightsOptions(), _ => OwnFolderResult.Own).NeedsOwnSessionsConfirmation.ShouldBeFalse();
    }

    [Fact]
    public void FolderFlag_MissingSourceFolder_NotRaised()
    {
        var flags = Eval(new SessionInsightsOptions(), _ => OwnFolderResult.Missing);

        flags.NeedsOwnSessionsConfirmation.ShouldBeFalse();
        flags.RaisedSourceFlags.ShouldBeEmpty();
    }

    [Fact]
    public void FolderFlag_DefaultFolders_NotRaised() =>
        Eval(new SessionInsightsOptions(), _ => OwnFolderResult.Own).ShouldSatisfyAllConditions(
            f => f.NeedsOwnSessionsConfirmation.ShouldBeFalse(),
            f => f.SourceFolderOutsideProfile.ShouldBeFalse(),
            f => f.ProcessUserDiffersFromSourceOwner.ShouldBeFalse());

    [Fact]
    public void FolderFlag_SourceInOwnSynchronisedFolder_NotRaised()
    {
        var options = new SessionInsightsOptions { ClaudeRoot = @"C:\Users\me\OneDrive\claude" };

        var flags = FolderFlags.Evaluate(options, name => name == "OneDrive" ? @"C:\Users\me\OneDrive" : null, _ => OwnFolderResult.Own, _ => false);

        flags.NeedsOwnSessionsConfirmation.ShouldBeFalse();
    }

    [Fact]
    public void FolderFlag_DataRootVariants_DoNotRaiseSourceFlags()
    {
        var flags = Eval(new SessionInsightsOptions { DataRoot = @"D:\Dropbox\data" }, _ => OwnFolderResult.Own);

        flags.DataRootConfigured.ShouldBeTrue();
        flags.DataRootSynchronised.ShouldBeTrue();
        flags.NeedsOwnSessionsConfirmation.ShouldBeFalse();
        flags.ProcessUserDiffersFromSourceOwner.ShouldBeFalse();
    }

    [Fact]
    public void FolderFlag_AllFourResolvedFoldersChecked_KindsWithoutRepeats()
    {
        var flags = Eval(new SessionInsightsOptions(), _ => OwnFolderResult.OtherOwner);

        flags.RaisedSourceFlags.ShouldBe([OwnFolderResult.OtherOwner]);
    }
}
