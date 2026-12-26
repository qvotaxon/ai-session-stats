using System;
using System.Linq;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

[Collection("Security")]
public sealed class SecurityFixtureEnvironmentTests
{
    private static readonly string[] SettingNames =
    [
        "SessionInsights__DataRoot",
        "SessionInsights__CopilotRoot",
        "SessionInsights__ClaudeRoot",
        "SessionInsights__ClaudeConfigDir",
        "SessionInsights__CopilotHome",
        "SessionInsights__StaticFilesPath",
    ];

    [Fact]
    public void Disposing_the_fixture_restores_the_environment_variables_it_set()
    {
        var before = SettingNames.ToDictionary(name => name, Environment.GetEnvironmentVariable);

        var fixture = new SecurityFixture();
        SettingNames.ShouldAllBe(name => Environment.GetEnvironmentVariable(name) != before[name], "the fixture should point every root at its temp folder");
        fixture.Dispose();

        foreach (var name in SettingNames)
        {
            Environment.GetEnvironmentVariable(name).ShouldBe(before[name], name + " should be back to its earlier value");
        }
    }
}
