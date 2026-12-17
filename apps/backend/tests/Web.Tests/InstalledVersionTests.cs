using System.Reflection;
using SessionInsights.Application.Common;
using SessionInsights.Web;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

public sealed class InstalledVersionTests
{
    [Theory]
    [InlineData("1.2.3+0123abcd", "1.2.3")]
    [InlineData("1.2.3-preview+0123abcd", "1.2.3-preview")]
    [InlineData("1.2.3", "1.2.3")]
    public void Build_metadata_after_the_plus_is_cut(string informational, string expected) =>
        AssemblyInstalledVersion.Cut(informational).ShouldBe(expected);

    [Fact]
    public void The_version_of_the_web_assembly_is_the_informational_version_without_build_metadata()
    {
        IInstalledVersion version = new AssemblyInstalledVersion(typeof(Program).Assembly);

        var informational = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        version.Value.ShouldBe(informational.Split('+')[0]);
        version.Value.ShouldNotBeNullOrWhiteSpace();
    }
}
