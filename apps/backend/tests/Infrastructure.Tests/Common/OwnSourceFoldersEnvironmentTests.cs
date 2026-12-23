using System;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Common;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Common;

/// <summary>
/// The start check of inherited folder variables against the real process environment and the real probe (issue #658). Each test sets a
/// variable itself and puts it back to the cleared state of <see cref="SessionInsights.Testing.InheritedFolderVariablesCleared"/>.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
[SupportedOSPlatform("windows")]
public sealed class OwnSourceFoldersEnvironmentTests
{
    private const string Claude = SessionInsightsOptions.ClaudeConfigDirVariable;
    private const string Copilot = SessionInsightsOptions.CopilotHomeVariable;

    private static void WithVariable(string name, string value, Action body)
    {
        var before = Environment.GetEnvironmentVariable(name);
        try
        {
            Environment.SetEnvironmentVariable(name, value);
            body();
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, before);
        }
    }

    [Fact]
    public void Validate_InheritedClaudeConfigDirRelative_RefusedNotFullyQualified()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows owners and volumes only.");

        WithVariable(Claude, @"relative\folder", () =>
            OwnSourceFolders.Validate(new SessionInsightsOptions()).ShouldHaveSingleItem().ShouldBe(new OwnFolderFailure(Claude, "not-fully-qualified")));
    }

    [Fact]
    public void Validate_InheritedCopilotHomeSystemDirectory_RefusedOtherOwner()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows owners and volumes only.");

        WithVariable(Copilot, Environment.SystemDirectory, () =>
            OwnSourceFolders.Validate(new SessionInsightsOptions()).ShouldHaveSingleItem().ShouldBe(new OwnFolderFailure(Copilot, "other-owner")));
    }

    [Fact]
    public void Validate_InheritedClaudeConfigDirTempFolder_Accepted()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows owners and volumes only.");
        var root = Path.Combine(Path.GetTempPath(), "si-inherited-env-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            WithVariable(Claude, root, () => OwnSourceFolders.Validate(new SessionInsightsOptions()).ShouldBeEmpty());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Validate_InheritedMissingFolderBelowTemp_AcceptedAndCreatesNothing()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows owners and volumes only.");
        var missing = Path.Combine(Path.GetTempPath(), "si-inherited-missing-" + Guid.NewGuid().ToString("N"), "claude");

        WithVariable(Claude, missing, () => OwnSourceFolders.Validate(new SessionInsightsOptions()).ShouldBeEmpty());

        Directory.Exists(missing).ShouldBeFalse();
        Directory.Exists(Path.GetDirectoryName(missing)).ShouldBeFalse();
    }

    [Fact]
    public void Validate_InheritedVariableUnchangedByTheCheck()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows owners and volumes only.");

        WithVariable(Claude, @"relative\folder", () =>
        {
            OwnSourceFolders.Validate(new SessionInsightsOptions());

            Environment.GetEnvironmentVariable(Claude).ShouldBe(@"relative\folder");
        });
    }

    [Fact]
    public void Validate_TwoArgumentSeam_ReadsNoEnvironment()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows owners and volumes only.");

        WithVariable(Copilot, @"relative\folder", () =>
            OwnSourceFolders.Validate(new SessionInsightsOptions(), _ => OwnFolderResult.OtherOwner).ShouldBeEmpty());
    }

    [Fact]
    public void Backstop_InheritedRefused_FailsWithoutTheValue()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows owners and volumes only.");

        WithVariable(Claude, @"relative\secret-folder-name", () =>
        {
            var services = new ServiceCollection();
            services.AddOptions<SessionInsightsOptions>();
            services.AddOwnSourceFoldersBackstop();
            using var provider = services.BuildServiceProvider();

            var ex = Should.Throw<OptionsValidationException>(() => _ = provider.GetRequiredService<IOptions<SessionInsightsOptions>>().Value);

            ex.Message.ShouldContain(Claude);
            ex.Message.ShouldContain("not-fully-qualified");
            ex.Message.ShouldNotContain("secret-folder-name");
        });
    }
}
