using System;
using System.Collections.Generic;
using Shouldly;
using Xunit;

namespace SessionInsights.Open.Tests;

public sealed class DataRootTests
{
    private const string LocalAppData = @"C:\Users\someone\AppData\Local";

    private static Func<string, string?> Environment(string? dataRoot) =>
        name => name == "SessionInsights__DataRoot" ? dataRoot : null;

    [Fact]
    public void The_environment_variable_names_the_data_root_when_it_is_set()
    {
        DataRoot.TokenPath(Environment(@"D:\Scratch\Data"), LocalAppData).ShouldBe(@"D:\Scratch\Data\token", StringCompareShould.IgnoreCase);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void The_default_data_root_is_used_when_the_variable_is_unset_or_empty(string? value)
    {
        DataRoot.TokenPath(Environment(value), LocalAppData).ShouldBe(@"C:\Users\someone\AppData\Local\SessionInsights\token", StringCompareShould.IgnoreCase);
    }

    [Fact]
    public void The_variable_has_the_name_the_other_launchers_use()
    {
        DataRoot.EnvironmentVariable.ShouldBe("SessionInsights__DataRoot");
    }

    [Theory]
    [InlineData("0123456789abcdefghijklmnopqrstuvwxyzABCDEFG", "0123456789abcdefghijklmnopqrstuvwxyzABCDEFG")]
    [InlineData("0123456789abcdefghijklmnopqrstuvwxyzABCDEFG\r\n", "0123456789abcdefghijklmnopqrstuvwxyzABCDEFG")]
    [InlineData("  0123456789abcdefghijklmnopqrstuvwxyzABCDEFG  ", "0123456789abcdefghijklmnopqrstuvwxyzABCDEFG")]
    [InlineData("-_-_-_-_-_-_-_-_-_-_-_-_-_-_-_-_-_-_-_-_-_-", "-_-_-_-_-_-_-_-_-_-_-_-_-_-_-_-_-_-_-_-_-_-")]
    public void A_token_of_43_url_safe_characters_is_valid_after_trimming(string text, string expected)
    {
        DataRoot.ValidToken(text).ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("0123456789abcdefghijklmnopqrstuvwxyzABCDEFGH")]
    [InlineData("0123456789abcdefghijklmnopqrstuvwxyzABCDEF+")]
    [InlineData("0123456789abcdefghijklmnopqrstuvwxyz ABCDEF")]
    [InlineData("0123456789abcdefghijklmnopqrstuvwxyzABC\nDEF")]
    public void Anything_else_is_not_a_token(string? text)
    {
        DataRoot.ValidToken(text).ShouldBeNull();
    }
}
