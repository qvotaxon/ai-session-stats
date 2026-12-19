using System;
using SessionInsights.Application.Sessions;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests;

public sealed class SemanticVersionOrderTests
{
    [Theory]
    [InlineData("0.9.0", "0.36.0", -1)]
    [InlineData("1.0.0", "0.99.99", 1)]
    [InlineData("1.0.0-alpha", "1.0.0", -1)]
    [InlineData("1.0.0-alpha", "1.0.0-alpha.1", -1)]
    [InlineData("1.0.0-alpha.1", "1.0.0-alpha.beta", -1)]
    [InlineData("1.0.0-beta.2", "1.0.0-beta.11", -1)]
    [InlineData("1.0.0-beta", "1.0.0-rc.1", -1)]
    [InlineData("1.0.0+a", "1.0.0+b", 0)]
    [InlineData(null, "0.0.0", -1)]
    [InlineData(null, null, 0)]
    [InlineData("99999999999999999999.0.0", "9.0.0", 1)]
    [InlineData("01.0.0", "1.0.0", 0)]
    [InlineData("1.0.0-a..b", "1.0.0-a.b", -1)]
    [InlineData("1.0.0", "not a version", 1)]
    [InlineData("not a version", "not a version too", -1)]
    public void Compare_orders_by_semver_precedence(string? x, string? y, int expected)
    {
        SemanticVersionOrder.Instance.Compare(x, y).ShouldBe(expected);
        SemanticVersionOrder.Instance.Compare(y, x).ShouldBe(-expected);
    }

    [Fact]
    public void Instance_sorts_a_list_by_semver_precedence()
    {
        string?[] versions = ["0.36.0", null, "0.9.0", "0.10.0"];

        Array.Sort(versions, SemanticVersionOrder.Instance);

        versions.ShouldBe([null, "0.9.0", "0.10.0", "0.36.0"]);
    }
}
