using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Common;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Common;

/// <summary>The limit of issue #511 with a fake probe: which options are checked, which results refuse, and what a failure says.</summary>
public sealed class OwnSourceFoldersTests
{
    private const string Value = @"C:\Users\someone\secret-folder-name";

    public static TheoryData<string> Options => new() { "ClaudeRoot", "CopilotRoot", "ClaudeConfigDir", "CopilotHome" };

    private static SessionInsightsOptions With(string option, string? value) => option switch
    {
        "ClaudeRoot" => new SessionInsightsOptions { ClaudeRoot = value },
        "CopilotRoot" => new SessionInsightsOptions { CopilotRoot = value },
        "ClaudeConfigDir" => new SessionInsightsOptions { ClaudeConfigDir = value },
        _ => new SessionInsightsOptions { CopilotHome = value },
    };

    private static IReadOnlyList<OwnFolderFailure> Validate(SessionInsightsOptions options, OwnFolderResult result, List<string>? seen = null) =>
        OwnSourceFolders.Validate(options, path =>
        {
            seen?.Add(path);
            return result;
        });

    [Theory]
    [MemberData(nameof(Options))]
    public void Options_ConfiguredFolderInsideProfile_Accepted(string option) =>
        Validate(With(option, Value), OwnFolderResult.Own).ShouldBeEmpty();

    [Theory]
    [MemberData(nameof(Options))]
    public void Options_ConfiguredFolderOutsideProfile_Refused(string option)
    {
        var failures = Validate(With(option, Value), OwnFolderResult.OutsideProfile);

        failures.ShouldHaveSingleItem().ShouldBe(new OwnFolderFailure(option, "outside-profile"));
    }

    [Fact]
    public void Options_ConfiguredFolderOwnedByOtherUser_Refused() =>
        Validate(With("ClaudeRoot", Value), OwnFolderResult.OtherOwner).ShouldHaveSingleItem().Reason.ShouldBe("other-owner");

    [Fact]
    public void Options_ConfiguredFolderOwnedByOtherGroup_Refused() =>
        Validate(With("CopilotHome", Value), OwnFolderResult.OtherOwner).ShouldHaveSingleItem().Option.ShouldBe("CopilotHome");

    [Fact]
    public void Options_ConfiguredFolderAdministratorsOwnedTokenHasAdministrators_Accepted()
    {
        // The probe maps an Administrators-owned folder to Own while the token holds that group (OwnFolderRulesTests); here Own passes.
        Validate(With("ClaudeConfigDir", Value), OwnFolderResult.Own).ShouldBeEmpty();
    }

    [Fact]
    public void Options_ConfiguredFolderOwnerUnknown_Refused() =>
        Validate(With("ClaudeRoot", Value), OwnFolderResult.OwnerUnknown).ShouldHaveSingleItem().Reason.ShouldBe("owner-unknown");

    [Fact]
    public void Options_ConfiguredRelocatedOwnFolderOutsideProfile_Refused() =>
        Validate(With("CopilotRoot", Value), OwnFolderResult.OutsideProfile).ShouldHaveSingleItem().Reason.ShouldBe("outside-profile");

    [Fact]
    public void Options_ConfiguredFolderMissingUnderProfile_Accepted() =>
        Validate(With("ClaudeRoot", Value), OwnFolderResult.Missing).ShouldBeEmpty();

    [Theory]
    [InlineData(OwnFolderResult.NotFullyQualified, "not-fully-qualified")]
    [InlineData(OwnFolderResult.NotLocal, "not-local")]
    public void Options_RelativeDeviceOrNetworkFolder_Refused(OwnFolderResult result, string reason) =>
        Validate(With("ClaudeRoot", Value), result).ShouldHaveSingleItem().Reason.ShouldBe(reason);

    [Fact]
    public void Options_InputRulesRunWithTheRealProbeBeforeAnyDisk()
    {
        var failures = OwnSourceFolders.Validate(new SessionInsightsOptions { ClaudeRoot = @"relative\folder", CopilotRoot = @"\\server\share\x" });

        failures.Select(f => (f.Option, f.Reason)).ShouldBe([("ClaudeRoot", "not-fully-qualified"), ("CopilotRoot", "not-local")]);
    }

    [Fact]
    public void Options_FailureNamesOptionAndKindNoValue()
    {
        var failures = Validate(With("ClaudeRoot", Value), OwnFolderResult.OutsideProfile);

        failures.ShouldHaveSingleItem().ToString().ShouldNotContain("secret-folder-name");
        failures[0].Option.ShouldBe("ClaudeRoot");
    }

    [Fact]
    public void Options_NoFolderConfigured_Accepted()
    {
        var seen = new List<string>();

        Validate(new SessionInsightsOptions { ClaudeRoot = "", CopilotRoot = "  " }, OwnFolderResult.OutsideProfile, seen).ShouldBeEmpty();
        seen.ShouldBeEmpty();
    }

    [Fact]
    public void Options_InheritedVariableOutsideProfile_NotValidatedHere()
    {
        var seen = new List<string>();
        var before = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        // This overload takes no environment, so nothing is configured and no inherited variable is read: no probe call happens. The start check of inherited variables (issue #658) is tested in OwnSourceFoldersInheritedTests.
        Validate(new SessionInsightsOptions(), OwnFolderResult.OutsideProfile, seen).ShouldBeEmpty();

        seen.ShouldBeEmpty();
        Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR").ShouldBe(before);
    }

    [Fact]
    public void Options_EveryOptionChecked_OneFailureEach()
    {
        var all = new SessionInsightsOptions { ClaudeRoot = Value, CopilotRoot = Value, ClaudeConfigDir = Value, CopilotHome = Value };

        Validate(all, OwnFolderResult.OtherOwner).Select(f => f.Option).ShouldBe(["ClaudeRoot", "CopilotRoot", "ClaudeConfigDir", "CopilotHome"]);
    }

    [Fact]
    public void Backstop_ConfiguredFolderRefused_FailsOptionsValidationWithoutTheValue()
    {
        var services = new ServiceCollection();
        services.AddOptions<SessionInsightsOptions>().Configure(o => o.ClaudeRoot = @"relative\secret-folder-name");
        services.AddOwnSourceFoldersBackstop();
        using var provider = services.BuildServiceProvider();

        var ex = Should.Throw<OptionsValidationException>(() => _ = provider.GetRequiredService<IOptions<SessionInsightsOptions>>().Value);

        ex.Message.ShouldContain("ClaudeRoot");
        ex.Message.ShouldContain("not-fully-qualified");
        ex.Message.ShouldNotContain("secret-folder-name");
    }

    [Fact]
    public void Backstop_NothingConfigured_Passes()
    {
        var services = new ServiceCollection();
        services.AddOptions<SessionInsightsOptions>();
        services.AddOwnSourceFoldersBackstop();
        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<IOptions<SessionInsightsOptions>>().Value.ShouldNotBeNull();
    }
}
