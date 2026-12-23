using System;
using System.Collections.Generic;
using System.Linq;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Common;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Common;

/// <summary>
/// The start check of inherited folder variables (issue #658) with a fake probe and a fake environment: which variables are probed,
/// which results refuse, and what a failure says. Nothing here reads the machine's variables.
/// </summary>
public sealed class OwnSourceFoldersInheritedTests
{
    private const string Claude = SessionInsightsOptions.ClaudeConfigDirVariable;
    private const string Copilot = SessionInsightsOptions.CopilotHomeVariable;
    private const string Secret = @"D:\inherited\secret-folder-name";

    private static Func<string, string?> Environment(params (string Name, string? Value)[] variables) =>
        name => variables.Where(v => v.Name == name).Select(v => v.Value).FirstOrDefault();

    private static IReadOnlyList<OwnFolderFailure> Validate(
        SessionInsightsOptions options, Func<string, string?> environment, OwnFolderResult result, List<string>? seen = null) =>
        OwnSourceFolders.Validate(options, path =>
        {
            seen?.Add(path);
            return result;
        }, environment);

    [Theory]
    [InlineData(Claude)]
    [InlineData(Copilot)]
    public void Inherited_OtherOwner_RefusedWithVariableName(string variable) =>
        Validate(new SessionInsightsOptions(), Environment((variable, Secret)), OwnFolderResult.OtherOwner)
            .ShouldHaveSingleItem().ShouldBe(new OwnFolderFailure(variable, "other-owner"));

    [Fact]
    public void Inherited_OwnerUnknown_Refused() =>
        Validate(new SessionInsightsOptions(), Environment((Claude, Secret)), OwnFolderResult.OwnerUnknown)
            .ShouldHaveSingleItem().ShouldBe(new OwnFolderFailure(Claude, "owner-unknown"));

    [Fact]
    public void Inherited_NotLocal_Refused() =>
        Validate(new SessionInsightsOptions(), Environment((Copilot, Secret)), OwnFolderResult.NotLocal)
            .ShouldHaveSingleItem().ShouldBe(new OwnFolderFailure(Copilot, "not-local"));

    [Fact]
    public void Inherited_NotFullyQualified_Refused() =>
        Validate(new SessionInsightsOptions(), Environment((Claude, "relative")), OwnFolderResult.NotFullyQualified)
            .ShouldHaveSingleItem().ShouldBe(new OwnFolderFailure(Claude, "not-fully-qualified"));

    [Fact]
    public void Inherited_OwnInsideProfile_Accepted() =>
        Validate(new SessionInsightsOptions(), Environment((Claude, Secret), (Copilot, Secret)), OwnFolderResult.Own).ShouldBeEmpty();

    [Fact]
    public void Inherited_Missing_Accepted() =>
        Validate(new SessionInsightsOptions(), Environment((Claude, Secret), (Copilot, Secret)), OwnFolderResult.Missing).ShouldBeEmpty();

    [Fact]
    public void Inherited_OwnOutsideProfileOnLocalDrive_AcceptedNoFailure() =>
        Validate(new SessionInsightsOptions(), Environment((Claude, Secret), (Copilot, Secret)), OwnFolderResult.OutsideProfile).ShouldBeEmpty();

    [Fact]
    public void Inherited_DefaultWithOtherOwner_NotRefused()
    {
        var seen = new List<string>();

        // Nothing is inherited, so the default folders are resolved but never probed here: they only raise the folder flag.
        Validate(new SessionInsightsOptions(), Environment(), OwnFolderResult.OtherOwner, seen).ShouldBeEmpty();
        seen.ShouldBeEmpty();
    }

    [Fact]
    public void Inherited_ShadowedByConfiguredOption_NotProbed()
    {
        var seen = new List<string>();
        var options = new SessionInsightsOptions { ClaudeConfigDir = @"C:\configured\claude" };

        Validate(options, Environment((Claude, Secret)), OwnFolderResult.Own, seen).ShouldBeEmpty();

        seen.ShouldBe([@"C:\configured\claude"]);
    }

    [Theory]
    [InlineData(Claude)]
    [InlineData(Copilot)]
    public void Inherited_ProbeReceivesTheResolvedValue(string variable)
    {
        var seen = new List<string>();
        var options = new SessionInsightsOptions();
        var environment = Environment((variable, Secret));

        Validate(options, environment, OwnFolderResult.Own, seen);

        var resolved = variable == Claude ? options.ResolveClaudeConfigDir(environment) : options.ResolveCopilotHome(environment);
        seen.ShouldBe([resolved]);
    }

    [Fact]
    public void Inherited_FailureNamesVariableAndReasonNoValue()
    {
        var failure = Validate(new SessionInsightsOptions(), Environment((Claude, Secret)), OwnFolderResult.OtherOwner).ShouldHaveSingleItem();

        failure.ToString().ShouldNotContain("secret-folder-name");
        failure.Option.ShouldBe("CLAUDE_CONFIG_DIR");
    }

    [Fact]
    public void Inherited_ConfiguredAndInherited_BothReportedInOrder()
    {
        var options = new SessionInsightsOptions { ClaudeRoot = Secret };

        var failures = Validate(options, Environment((Copilot, Secret), (Claude, Secret)), OwnFolderResult.OtherOwner);

        failures.Select(f => f.Option).ShouldBe(["ClaudeRoot", Claude, Copilot]);
    }

    [Fact]
    public void Inherited_DerivedRootsNotProbedSeparately()
    {
        var seen = new List<string>();

        Validate(new SessionInsightsOptions(), Environment((Claude, Secret), (Copilot, Secret + "2")), OwnFolderResult.Own, seen);

        // Links below an accepted folder are issue #659: only the variable's own value is probed.
        seen.ShouldBe([Secret, Secret + "2"]);
    }

    [Theory]
    [InlineData(@"relative\folder", "not-fully-qualified")]
    [InlineData("\"C:\\x\"", "not-fully-qualified")]
    [InlineData(@"~\.claude", "not-fully-qualified")]
    [InlineData(@"\\server\share\x", "not-local")]
    public void Inherited_InputRulesWithRealProbe_RefusedBeforeDisk(string value, string reason) =>
        OwnSourceFolders.Validate(new SessionInsightsOptions(), OwnFolderProbe.Check, Environment((Claude, value)))
            .ShouldHaveSingleItem().ShouldBe(new OwnFolderFailure(Claude, reason));
}
