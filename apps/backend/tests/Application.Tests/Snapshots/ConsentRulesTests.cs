using System;
using System.Collections.Generic;
using System.Linq;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.Snapshots;

public sealed class ConsentRulesTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    private static ConsentAnswer A(ConsentAction action, int version, int minute) => new(action, version, T0.AddMinutes(minute));

    private static ConsentState State(int current, params ConsentAnswer[] answers) =>
        ConsentRules.StateOf(ConsentKinds.UsageHistory, answers, current, answers);

    [Fact]
    public void ConsentState_EachRuleInOrder()
    {
        State(1).ShouldBe(ConsentState.NotAsked);
        State(1, A(ConsentAction.Give, 1, 1), A(ConsentAction.Withdraw, 1, 2)).ShouldBe(ConsentState.Withdrawn);
        State(1, A(ConsentAction.Give, 1, 1)).ShouldBe(ConsentState.Given);
        State(2, A(ConsentAction.Give, 1, 1)).ShouldBe(ConsentState.NewTextPending);
        State(2, A(ConsentAction.Give, 1, 1), A(ConsentAction.Decline, 2, 2)).ShouldBe(ConsentState.NewTextDeclined);
        State(1, A(ConsentAction.Decline, 1, 1)).ShouldBe(ConsentState.Declined);
        State(1, A(ConsentAction.Give, 1, 1), A(ConsentAction.Withdraw, 1, 2), A(ConsentAction.Decline, 1, 3)).ShouldBe(ConsentState.Declined);
    }

    [Fact]
    public void ConsentState_DeclineOlderTextWithStandingGive_NewTextPending() =>
        State(3, A(ConsentAction.Give, 1, 1), A(ConsentAction.Decline, 2, 2)).ShouldBe(ConsentState.NewTextPending);

    [Fact]
    public void ConsentState_DeclineAfterNewText_PromptDoesNotAskAgain()
    {
        var state = State(2, A(ConsentAction.Give, 1, 1), A(ConsentAction.Decline, 2, 2));
        ConsentRules.PromptAsks(ConsentKinds.UsageHistory, State(2, A(ConsentAction.Give, 1, 1)), dataHeld: true).ShouldBeTrue();
        ConsentRules.PromptAsks(ConsentKinds.UsageHistory, state, dataHeld: true).ShouldBeFalse();
    }

    [Fact]
    public void ConsentState_ClosingSendsDecline_AsksOnce()
    {
        ConsentRules.PromptAsks(ConsentKinds.UsageHistory, ConsentState.NotAsked, dataHeld: false).ShouldBeTrue();
        ConsentRules.PromptAsks(ConsentKinds.UsageHistory, State(1, A(ConsentAction.Decline, 1, 1)), dataHeld: false).ShouldBeFalse();
        ConsentRules.PromptAsks(ConsentKinds.UsageHistory, ConsentState.RecordMissing, dataHeld: true).ShouldBeTrue();
        ConsentRules.PromptAsks(ConsentKinds.UsageHistory, ConsentState.RecordMissing, dataHeld: false).ShouldBeFalse();
        ConsentRules.PromptAsks(ConsentKinds.AgentNames, ConsentState.NotAsked, dataHeld: false).ShouldBeFalse();
    }

    [Fact]
    public void ConsentState_AgentNamesAnswerBeforeHistoryWithdrawal_NotAsked()
    {
        var history = new[] { A(ConsentAction.Give, 1, 1), A(ConsentAction.Withdraw, 1, 5), A(ConsentAction.Give, 1, 8) };
        var names = new[] { A(ConsentAction.Give, 1, 2), A(ConsentAction.Withdraw, 1, 5) };
        ConsentRules.StateOf(ConsentKinds.AgentNames, names, 1, history).ShouldBe(ConsentState.NotAsked);
    }

    [Fact]
    public void ConsentStore_DerivedGivenAtWithdrawnAtTextVersion()
    {
        var answers = new[] { A(ConsentAction.Give, 1, 1), A(ConsentAction.Withdraw, 1, 2), A(ConsentAction.Give, 2, 3), A(ConsentAction.Decline, 3, 4) };
        ConsentRules.GivenAt(answers).ShouldBe(T0.AddMinutes(3));
        ConsentRules.WithdrawnAt(answers).ShouldBe(T0.AddMinutes(2));
        ConsentRules.TextVersion(answers).ShouldBe(2);
        ConsentRules.GivenAt([]).ShouldBeNull();
    }

    [Fact]
    public void ConsentStore_NewTextVersion_PausesThatKindOnly()
    {
        var give = new[] { A(ConsentAction.Give, 1, 1) };
        var catalogue = new ConsentCatalogue(new Dictionary<string, int> { [ConsentKinds.UsageHistory] = 1, [ConsentKinds.AgentNames] = 2 });
        ConsentRules.StateOf(ConsentKinds.UsageHistory, give, catalogue.CurrentVersion(ConsentKinds.UsageHistory), give).ShouldBe(ConsentState.Given);
        ConsentRules.StateOf(ConsentKinds.AgentNames, give, catalogue.CurrentVersion(ConsentKinds.AgentNames), give).ShouldBe(ConsentState.NewTextPending);
    }

    [Theory]
    [InlineData(ConsentKinds.UsageHistory)]
    [InlineData(ConsentKinds.AgentNames)]
    public void ConsentStore_EveryTextVersion_ResolvesToText(string kind)
    {
        foreach (var version in Enumerable.Range(1, ConsentCatalogue.Default.CurrentVersion(kind)))
        {
            ConsentTexts.Get(kind, version, ConsentTextVariant.DefaultFolder).ShouldNotBeNull();
        }

        ConsentTexts.Get(kind, ConsentCatalogue.Default.CurrentVersion(kind) + 1, ConsentTextVariant.DefaultFolder).ShouldBeNull();

        foreach (var entry in ConsentTexts.History.Where(entry => entry.Kind == kind))
        {
            foreach (var variant in Enum.GetValues<ConsentTextVariant>())
            {
                foreach (var form in Enum.GetValues<ConsentTextForm>())
                {
                    ConsentTexts.Get(kind, entry.Version, entry.Revision, variant, form).ShouldNotBeNull();
                }
            }
        }
    }

    [Theory]
    [InlineData(ConsentKinds.UsageHistory)]
    [InlineData(ConsentKinds.AgentNames)]
    public void ConsentTexts_EachHasCoverageUseAndBothConsequences(string kind)
    {
        var text = ConsentTexts.Get(kind, 1, ConsentTextVariant.DefaultFolder)!.Full;
        text.ShouldContain("What it covers:");
        text.ShouldContain("What it is used for:");
        text.ShouldContain("The consequence of granting it:");
        text.ShouldContain("The consequence of not granting it:");
        text.ShouldContain("on your computer");
        text.ShouldContain("in one action");
        text.ToLowerInvariant().ShouldNotContain("risk");
    }

    [Fact]
    public void ConsentTexts_History_SaysNamesWithdrawnAndDeleted()
    {
        var text = ConsentTexts.Get(ConsentKinds.UsageHistory, 1, ConsentTextVariant.DefaultFolder)!.Full;
        text.ShouldContain("also withdraws your consent to keep the names");
        text.ShouldContain("deletes those names");
    }

    [Theory]
    [InlineData(ConsentKinds.UsageHistory)]
    [InlineData(ConsentKinds.AgentNames)]
    public void ConsentTexts_NoEncryptionOrNeverConnectsClaim(string kind)
    {
        foreach (var variant in Enum.GetValues<ConsentTextVariant>())
        {
            var text = ConsentTexts.Get(kind, 1, variant)!.Full.ToLowerInvariant();
            text.ShouldNotContain("encrypt");
            text.ShouldNotContain("never connect");
            text.ShouldNotContain("offline");
        }
    }

    [Fact]
    public void ConsentTexts_ConfiguredDataRoot_UsesConfiguredFolderForm()
    {
        var text = ConsentTexts.Get(ConsentKinds.UsageHistory, 1, ConsentTextVariant.ConfiguredFolder)!.Full;
        text.ShouldContain("in the folder you configured");
        text.ShouldNotContain("your own user folder");
        ConsentTexts.Get(ConsentKinds.UsageHistory, 1, ConsentTextVariant.DefaultFolder)!.Full.ShouldContain("in your own user folder");
    }

    [Fact]
    public void ConsentTexts_SynchronisedDataRoot_UsesSynchronisedForm()
    {
        var text = ConsentTexts.Get(ConsentKinds.UsageHistory, 1, ConsentTextVariant.SynchronisedFolder)!.Full;
        text.ShouldContain("synchronised");
        text.ShouldContain("sync client");
        text.ShouldContain("Session Insights sends none of these files");
        ConsentTexts.VariantFor(new FolderFlags(true, true, false, false)).ShouldBe(ConsentTextVariant.SynchronisedFolder);
        ConsentTexts.VariantFor(new FolderFlags(true, false, false, false)).ShouldBe(ConsentTextVariant.ConfiguredFolder);
        ConsentTexts.VariantFor(new FolderFlags(false, false, false, false)).ShouldBe(ConsentTextVariant.DefaultFolder);
    }

    [Theory]
    [InlineData(ConsentKinds.UsageHistory)]
    [InlineData(ConsentKinds.AgentNames)]
    public void ConsentTexts_EachVariant_PinsItsClaims(string kind)
    {
        foreach (var syncVariant in new[] { ConsentTextVariant.SynchronisedFolder, ConsentTextVariant.SynchronisedDefaultFolder })
        {
            var sync = ConsentTexts.Get(kind, 1, syncVariant)!.Full;
            sync.ShouldContain("copies the files in it to its cloud");
            sync.ShouldContain("Session Insights sends none of these files");
            sync.ShouldNotContain("itself sends nothing");
            sync.ShouldNotContain("not sent anywhere");
            sync.ShouldNotContain("not shared");
        }

        foreach (var variant in new[] { ConsentTextVariant.DefaultFolder, ConsentTextVariant.ConfiguredFolder })
        {
            var text = ConsentTexts.Get(kind, 1, variant)!.Full;
            text.ShouldContain(kind == ConsentKinds.UsageHistory
                ? "Session Insights sends it to nobody and shares it with nobody"
                : "Session Insights sends these names to nobody and shares them with nobody");
            text.ShouldNotContain("cloud");
        }
    }

    [Fact]
    public void ConsentTexts_SynchronisedDefaultRoot_DoesNotSayConfigured()
    {
        var flags = new FolderFlags(false, true, false, false);
        ConsentTexts.VariantFor(flags).ShouldBe(ConsentTextVariant.SynchronisedDefaultFolder);
        var text = ConsentTexts.Get(ConsentKinds.UsageHistory, 1, ConsentTextVariant.SynchronisedDefaultFolder)!.Full;
        text.ShouldNotContain("configured");
        text.ShouldContain("in your own user folder");
    }

    [Theory]
    [InlineData(ConsentKinds.UsageHistory)]
    [InlineData(ConsentKinds.AgentNames)]
    public void ConsentTexts_NetworkRoot_SaysOnlyWhatIsTrue(string kind)
    {
        foreach (var variant in new[] { ConsentTextVariant.NetworkFolder, ConsentTextVariant.NetworkDefaultFolder })
        {
            foreach (var storedData in new[] { false, true })
            {
                var text = ConsentTexts.Get(kind, 1, variant, storedData)!;
                text.Full.ShouldContain("network location");
                text.Full.ShouldNotContain("on your computer");
                text.Full.ShouldNotContain("not sent anywhere");
                text.Full.ShouldNotContain("not shared");
                text.Full.Contains("configured", StringComparison.Ordinal).ShouldBe(variant == ConsentTextVariant.NetworkFolder);
                text.ConsequenceOfNotGranting.Contains("What is already stored stays in that folder", StringComparison.Ordinal).ShouldBe(storedData);
            }
        }
    }

    [Theory]
    [InlineData(true, false, ConsentTextVariant.NetworkFolder)]
    [InlineData(true, true, ConsentTextVariant.NetworkFolder)]
    [InlineData(false, false, ConsentTextVariant.NetworkDefaultFolder)]
    [InlineData(false, true, ConsentTextVariant.NetworkDefaultFolder)]
    public void VariantFor_NetworkRoot_WinsOverConfiguredAndSynchronised(bool configured, bool synchronised, ConsentTextVariant expected) =>
        ConsentTexts.VariantFor(new FolderFlags(configured, synchronised, false, false) { DataRootNetwork = true }).ShouldBe(expected);

    [Fact]
    public void ConsentTexts_History_SaysWhatIsStoredAtTheTrueGranularity()
    {
        var text = ConsentTexts.Get(ConsentKinds.UsageHistory, 1, ConsentTextVariant.DefaultFolder)!.Full;
        foreach (var part in new[] { "for each session, transcript file, day and model", "tokens", "tool calls and failures", "recorded hook runs and failures", "how often skills and subagents ran", "whether a harness plugin was in use.", "which models a session used", "session is stored with its id", "never holds prompts" })
        {
            text.ShouldContain(part);
        }
    }

    [Theory]
    [InlineData(ConsentKinds.UsageHistory)]
    [InlineData(ConsentKinds.AgentNames)]
    public void ConsentTexts_NotGranting_SaysStoredDataStaysWhenDataExists(string kind)
    {
        ConsentTexts.Get(kind, 1, ConsentTextVariant.DefaultFolder)!.ConsequenceOfNotGranting.ShouldNotContain("already stored");
        ConsentTexts.Get(kind, 1, ConsentTextVariant.DefaultFolder, storedDataExists: true)!.ConsequenceOfNotGranting
            .ShouldContain("What is already stored stays on your computer");
    }

    [Fact]
    public void ConsentTexts_HistoryAndNames_SayTheSameUnit()
    {
        ConsentTexts.Get(ConsentKinds.UsageHistory, 1, ConsentTextVariant.DefaultFolder)!.Covers.ShouldContain("for each session, transcript file, day and model");
        ConsentTexts.Get(ConsentKinds.AgentNames, 1, ConsentTextVariant.DefaultFolder)!.Covers.ShouldContain("for each session, transcript file, day and model");
    }

    [Fact]
    public void ConsentTexts_Names_SaysPerSessionAndDay() =>
        ConsentTexts.Get(ConsentKinds.AgentNames, 1, ConsentTextVariant.DefaultFolder)!.Covers.ShouldContain("for each session, transcript file, day and model");

    private static FolderFlags Flags(SessionInsightsOptions options, string? oneDrive = null, string? owner = null, string? user = "me") =>
        FolderFlags.Evaluate(
            options,
            name => name == "OneDrive" ? oneDrive : null,
            _ => owner is null ? OwnFolderResult.OwnerUnknown
                : string.Equals(owner, user, StringComparison.OrdinalIgnoreCase) ? OwnFolderResult.Own : OwnFolderResult.OtherOwner,
            _ => false);

    [Fact]
    public void FolderFlag_DataRootConfigured_Raised()
    {
        Flags(new SessionInsightsOptions { DataRoot = @"D:\data" }).DataRootConfigured.ShouldBeTrue();
        Flags(new SessionInsightsOptions()).DataRootConfigured.ShouldBeFalse();
    }

    [Theory]
    [InlineData(@"C:\Users\x\OneDrive\data", true)]
    [InlineData(@"C:\Users\x\OneDriveOther\data", false)]
    [InlineData(@"D:\Dropbox\data", true)]
    [InlineData(@"D:\google drive\data", true)]
    [InlineData(@"D:\Box\data", true)]
    [InlineData(@"D:\Boxes\data", false)]
    public void FolderFlag_SynchronisedFolder_Raised(string root, bool expected) =>
        Flags(new SessionInsightsOptions { DataRoot = root }, oneDrive: @"C:\Users\x\OneDrive").DataRootSynchronised.ShouldBe(expected);

    [Fact]
    public void FolderFlag_SourceRootOrConfigDirConfigured_Raised()
    {
        Flags(new SessionInsightsOptions { ClaudeConfigDir = @"D:\c" }).SourceOrConfigFolderConfigured.ShouldBeTrue();
        Flags(new SessionInsightsOptions { CopilotRoot = @"D:\c" }).SourceOrConfigFolderConfigured.ShouldBeTrue();
        Flags(new SessionInsightsOptions()).SourceOrConfigFolderConfigured.ShouldBeFalse();
    }

    [Fact]
    public void FolderFlag_ProcessUserDiffersFromSourceOwner_Raised()
    {
        Flags(new SessionInsightsOptions(), owner: "other").ProcessUserDiffersFromSourceOwner.ShouldBeTrue();
        Flags(new SessionInsightsOptions(), owner: "ME").ProcessUserDiffersFromSourceOwner.ShouldBeFalse();
        Flags(new SessionInsightsOptions(), owner: null).ProcessUserDiffersFromSourceOwner.ShouldBeTrue();
    }
}
