using System;
using System.IO;
using Shouldly;
using Xunit;

namespace SessionInsights.Open.Tests;

public sealed class LinkRuleTests
{
    private const string Guid = "0f8fad5b-d9cb-469f-a165-70867728950e";

    [Theory]
    [InlineData("session-insights:open?page=sessions")]
    [InlineData("session-insights:open?page=settings")]
    [InlineData("session-insights:open?page=changelog")]
    [InlineData("session-insights:open?page=session/" + Guid)]
    [InlineData("session-insights:open?page=session/0F8FAD5B-D9CB-469F-A165-70867728950E")]
    public void Accepts_exactly_the_prefix_and_an_allowed_page(string link) =>
        LinkRule.IsValid(link).ShouldBeTrue();

    [Theory]
    // Rejected before anything else: a leading dash would be read by powershell.exe as one of its own switches.
    [InlineData("-File")]
    [InlineData("-Command")]
    [InlineData("--")]
    [InlineData("-session-insights:open?page=sessions")]
    [InlineData("/?")]
    // Wrong or missing prefix, wrong scheme case.
    [InlineData("")]
    [InlineData("sessions")]
    [InlineData("Session-Insights:open?page=sessions")]
    [InlineData("SESSION-INSIGHTS:open?page=sessions")]
    [InlineData("session-insights:Open?page=sessions")]
    [InlineData("session-insights:open?Page=sessions")]
    [InlineData("session-insights://open?page=sessions")]
    [InlineData("session-insights:open?page=")]
    [InlineData(" session-insights:open?page=sessions")]
    // Page grammar: names are case-sensitive, nothing is decoded, no extra parts.
    [InlineData("session-insights:open?page=Sessions")]
    [InlineData("session-insights:open?page=machine")]
    [InlineData("session-insights:open?page=sessions/")]
    [InlineData("session-insights:open?page=sessions&port=1")]
    [InlineData("session-insights:open?page=sessions?x")]
    [InlineData("session-insights:open?page=sessions#x")]
    [InlineData("session-insights:open?page=..")]
    [InlineData("session-insights:open?page=session/")]
    [InlineData("session-insights:open?page=session/not-a-guid")]
    [InlineData("session-insights:open?page=session/{" + Guid + "}")]
    [InlineData("session-insights:open?page=session/" + Guid + "/x")]
    [InlineData("session-insights:open?page=session/0f8fad5bd9cb469fa16570867728950e")]
    // What the browsers hand over for characters that are not allowed (S1): none of it is decoded, all of it refused.
    [InlineData("session-insights:open?page=sessions%22")]
    [InlineData("session-insights:open?page=sessions%20x")]
    [InlineData("session-insights:open?page=sessions%5C")]
    [InlineData("session-insights:open?page=%41%2F")]
    [InlineData("session-insights:open?page=sessions%41")]
    [InlineData("session-insights:open?page=sessions%")]
    [InlineData("session-insights:open?page=%73essions")]
    // Raw characters that must never reach a command line.
    [InlineData("session-insights:open?page=sessions\"")]
    [InlineData("session-insights:open?page=sessions x")]
    [InlineData("session-insights:open?page=sessions\tx")]
    [InlineData("session-insights:open?page=sessions\nx")]
    [InlineData("session-insights:open?page=sessions\r")]
    [InlineData("session-insights:open?page=sessions\\")]
    [InlineData("session-insights:open?page=sessions\u0000")]
    [InlineData("session-insights:open?page=sessions\u001b")]
    [InlineData("session-insights:open?page=sessions\" -Command calc")]
    public void Rejects_everything_else(string link) => LinkRule.IsValid(link).ShouldBeFalse();

    [Theory]
    [InlineData(0xA0)]   // no-break space
    [InlineData(0x2028)] // line separator
    [InlineData(0x3000)] // ideographic space
    public void Rejects_unicode_whitespace(int codePoint) =>
        LinkRule.IsValid(LinkRule.Prefix + "sessions" + (char)codePoint).ShouldBeFalse();

    [Fact]
    public void Rejects_null()=> LinkRule.IsValid(null).ShouldBeFalse();

    [Fact]
    public void Rejects_a_link_over_the_length_cap_that_is_otherwise_valid()
    {
        var atCap = LinkRule.Prefix + "session/" + Guid;
        atCap.Length.ShouldBeLessThanOrEqualTo(LinkRule.MaxLength);
        LinkRule.IsValid(atCap).ShouldBeTrue();

        LinkRule.IsValid(atCap + new string('a', LinkRule.MaxLength)).ShouldBeFalse();
        LinkRule.IsValid(LinkRule.Prefix + new string('a', LinkRule.MaxLength)).ShouldBeFalse();
    }

    [Fact]
    public void Uses_the_same_page_grammar_and_length_cap_as_the_protocol_entry_point()
    {
        var entryPoint = File.ReadAllText(Path.Combine(RepositoryRoot(), "scripts", "open-session-insights.ps1"));

        entryPoint.ShouldContain($"$Page -cmatch '{LinkRule.PagePattern}'");
        entryPoint.ShouldContain($"$ArgumentPrefix = '{LinkRule.Prefix}'");
        entryPoint.ShouldContain($"$ArgumentMaxLength = {LinkRule.MaxLength}");
        entryPoint.ShouldContain(@"-cmatch '[%""\\\s]'");
    }

    internal static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "SessionInsights.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }
}
