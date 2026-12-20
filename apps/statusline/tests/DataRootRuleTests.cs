using System;
using System.IO;
using Shouldly;
using Xunit;

namespace SessionInsights.StatusLine.Tests;

// The server's rule (SessionInsightsOptions.ResolveDataRoot): a value that is not whitespace is used as it is, anything else
// falls back to the local application data folder plus SessionInsights. The folder is injected, never the real one.
public sealed class DataRootRuleTests
{
    private const string Folder = @"C:\made-up\LocalData";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   \t ")]
    public void An_unset_empty_or_whitespace_value_falls_back_to_the_injected_folder(string? variable) =>
        DataRootRule.Resolve(variable, () => Folder).ShouldBe(Path.Combine(Folder, "SessionInsights"));

    [Theory]
    [InlineData(@"C:\elsewhere\Root")]
    [InlineData(" C:\\padded ")]
    public void Any_other_value_is_used_as_it_is(string variable) =>
        DataRootRule.Resolve(variable, () => throw new InvalidOperationException("The folder was read.")).ShouldBe(variable);

    [Fact]
    public void The_fallback_does_not_read_the_LOCALAPPDATA_variable()
    {
        var original = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        try
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", @"C:\from-the-variable");

            DataRootRule.Resolve(null, () => Folder).ShouldBe(Path.Combine(Folder, "SessionInsights"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", original);
        }
    }
}
