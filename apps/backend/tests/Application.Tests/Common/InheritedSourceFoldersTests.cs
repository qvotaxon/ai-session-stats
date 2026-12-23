using System;
using System.Collections.Generic;
using SessionInsights.Application.Common;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.Common;

/// <summary>
/// Which folders come from an inherited environment variable (issue #658). The check at start and every reader use one resolution, so the
/// tests ask the resolution itself, with a fake environment, and never read the machine's variables.
/// </summary>
public sealed class InheritedSourceFoldersTests
{
    private const string Claude = SessionInsightsOptions.ClaudeConfigDirVariable;
    private const string Copilot = SessionInsightsOptions.CopilotHomeVariable;
    private const string InheritedFolder = @"D:\inherited\home";

    private static Func<string, string?> Environment(params (string Name, string? Value)[] variables)
    {
        var map = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (name, value) in variables)
        {
            map[name] = value;
        }

        return name => map.GetValueOrDefault(name);
    }

    private static SessionInsightsOptions WithHomeOption(string variable, string? value) =>
        variable == Claude ? new SessionInsightsOptions { ClaudeConfigDir = value } : new SessionInsightsOptions { CopilotHome = value };

    private static string Resolved(SessionInsightsOptions options, string variable, Func<string, string?> environment) =>
        variable == Claude ? options.ResolveClaudeConfigDir(environment) : options.ResolveCopilotHome(environment);

    [Theory]
    [InlineData(Claude)]
    [InlineData(Copilot)]
    public void Inherited_VariableSetOptionBlank_ReturnsVariableAndResolvedValue(string variable)
    {
        var options = new SessionInsightsOptions();
        var environment = Environment((variable, InheritedFolder));

        var inherited = options.InheritedSourceFolders(environment);

        inherited.ShouldBe([(variable, InheritedFolder)]);
        Resolved(options, variable, environment).ShouldBe(InheritedFolder);
    }

    [Theory]
    [InlineData(Claude, @"C:\x", false)]
    [InlineData(Claude, "  ", true)]
    [InlineData(Claude, "", true)]
    [InlineData(Claude, null, true)]
    [InlineData(Copilot, @"C:\x", false)]
    [InlineData(Copilot, "  ", true)]
    [InlineData(Copilot, "", true)]
    [InlineData(Copilot, null, true)]
    public void Inherited_OptionValue_ShadowsVariableOnlyWhenNotBlank(string variable, string? option, bool expectedInherited)
    {
        var options = WithHomeOption(variable, option);
        var environment = Environment((variable, InheritedFolder));

        var inherited = options.InheritedSourceFolders(environment);

        inherited.Count.ShouldBe(expectedInherited ? 1 : 0);
        if (expectedInherited)
        {
            Resolved(options, variable, environment).ShouldBe(InheritedFolder);
        }
    }

    [Theory]
    [InlineData(Claude, @"C:\x")]
    [InlineData(Claude, "  ")]
    [InlineData(Claude, "")]
    [InlineData(Claude, null)]
    [InlineData(Copilot, @"C:\x")]
    [InlineData(Copilot, "  ")]
    [InlineData(Copilot, "")]
    [InlineData(Copilot, null)]
    public void Inherited_OriginMatchesResolve(string variable, string? option)
    {
        var options = WithHomeOption(variable, option);
        var environment = Environment((variable, InheritedFolder));

        var inherited = options.InheritedSourceFolders(environment);
        var resolved = Resolved(options, variable, environment);

        // The check value and the use value come from one function: a value is returned exactly when the resolution uses it.
        (inherited.Count == 1).ShouldBe(resolved == InheritedFolder);
        foreach (var (name, value) in inherited)
        {
            name.ShouldBe(variable);
            value.ShouldBe(resolved);
        }
    }

    [Theory]
    [InlineData(Claude)]
    [InlineData(Copilot)]
    public void Inherited_RootOptionConfigured_DoesNotShadowHomeVariable(string variable)
    {
        // settings.json, the marketplace read, the Evolve delete and the child CLIs still use the home, so a root option does not hide it.
        var options = variable == Claude
            ? new SessionInsightsOptions { ClaudeRoot = @"C:\roots\claude", ClaudeConfigDir = " " }
            : new SessionInsightsOptions { CopilotRoot = @"C:\roots\copilot", CopilotHome = " " };

        options.InheritedSourceFolders(Environment((variable, InheritedFolder))).ShouldBe([(variable, InheritedFolder)]);
    }

    [Theory]
    [InlineData(Claude, null)]
    [InlineData(Claude, "")]
    [InlineData(Claude, "  ")]
    [InlineData(Copilot, null)]
    [InlineData(Copilot, "")]
    [InlineData(Copilot, "  ")]
    public void Inherited_BlankOrWhitespaceVariable_NotReturned(string variable, string? value)
    {
        var options = new SessionInsightsOptions();

        options.InheritedSourceFolders(Environment((variable, value))).ShouldBeEmpty();
    }

    [Fact]
    public void Inherited_BothVariablesSet_ReturnsClaudeThenCopilot()
    {
        var environment = Environment((Copilot, @"D:\copilot"), (Claude, @"D:\claude"));

        new SessionInsightsOptions().InheritedSourceFolders(environment).ShouldBe([(Claude, @"D:\claude"), (Copilot, @"D:\copilot")]);
    }

    [Fact]
    public void Inherited_NothingSet_ReturnsNothing() =>
        new SessionInsightsOptions().InheritedSourceFolders(Environment()).ShouldBeEmpty();

    [Fact]
    public void Resolve_ParameterlessEqualsOverloadWithProcessEnvironment()
    {
        var options = new SessionInsightsOptions();

        options.ResolveClaudeConfigDir().ShouldBe(options.ResolveClaudeConfigDir(System.Environment.GetEnvironmentVariable));
        options.ResolveCopilotHome().ShouldBe(options.ResolveCopilotHome(System.Environment.GetEnvironmentVariable));
    }

    [Fact]
    public void VariableConstants_AreTheNamesTheCliReads()
    {
        SessionInsightsOptions.ClaudeConfigDirVariable.ShouldBe("CLAUDE_CONFIG_DIR");
        SessionInsightsOptions.CopilotHomeVariable.ShouldBe("COPILOT_HOME");
    }
}
