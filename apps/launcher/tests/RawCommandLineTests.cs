using Shouldly;
using Xunit;

namespace SessionInsights.Open.Tests;

public sealed class RawCommandLineTests
{
    private const string Own = @"C:\Users\someone\AppData\Local\SessionInsights\SessionInsights.Open.exe";
    private const string Link = "session-insights:open?page=sessions";

    [Fact]
    public void Accepts_exactly_the_own_path_and_one_quoted_argument()
    {
        RawCommandLine.TryGetLink($"\"{Own}\" \"{Link}\"", Own, out var link).ShouldBeTrue();
        link.ShouldBe(Link);
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("  ")]
    public void Ignores_spaces_at_the_very_end_of_the_raw_line_and_nowhere_else(string trailing)
    {
        // Start-Process and some launchers leave a space after the last quote.
        RawCommandLine.TryGetLink($"\"{Own}\" \"{Link}\"{trailing}", Own, out var link).ShouldBeTrue();
        link.ShouldBe(Link);
    }

    [Fact]
    public void Does_not_treat_a_no_break_space_as_a_space()
    {
        RawCommandLine.TryGetLink($"\"{Own}\" \"{Link}\"{(char)0xA0}", Own, out _).ShouldBeFalse();
    }

    [Fact]
    public void Compares_the_own_path_without_regard_to_case()
    {
        RawCommandLine.TryGetLink($"\"{Own.ToUpperInvariant()}\" \"{Link}\"", Own, out _).ShouldBeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("\"{own}\"")]                                   // no argument
    [InlineData("\"{own}\" ")]
    [InlineData("\"{own}\" \"\"")]                              // empty argument
    [InlineData("\"{own}\" {link}")]                            // argument not quoted
    [InlineData("\"{own}\"  \"{link}\"")]                       // two spaces
    [InlineData("\"{own}\" \"{link}")]                          // closing quote missing
    [InlineData(" \"{own}\" \"{link}\"")]                       // leading space
    [InlineData("\"{own}\"  \"{link}\" ")]                      // inner extra space, even with the allowed trailing one
    [InlineData("\"{own}\" \"{link}\"\t")]                      // trailing tab
    [InlineData("\"{own}\" \"{link}\" \t")]                     // a tab after the allowed space
    [InlineData("\"{own}\" \"{link}\"\n")]                      // trailing newline
    [InlineData("\"{own}\" \"{link}\"\r\n")]
    [InlineData("\"{own}\" \"{link}\" \n")]
    [InlineData("\"{own}\" \"{link}\" \"x\"")]                  // a second argument after the space
    [InlineData("\"{own}\" \"{link}\" x")]
    [InlineData("\"{own}\" \"{link}\" \"extra\"")]              // extra argument
    [InlineData("\"{own}\" \"{link}\" -File")]
    [InlineData("\"{own}\" \"x\" \"{link}\"")]                  // extra argument first
    [InlineData("\"{own}\" \"{link}\"\"")]                      // a quote inside the argument
    [InlineData("\"{own}\" \"sessions\"x\"{link}\"")]
    [InlineData("\"{own}\" \"session-insights:open?page=sessions\" \"")]
    [InlineData("{own} \"{link}\"")]                            // own path not quoted
    [InlineData("\"C:\\elsewhere\\SessionInsights.Open.exe\" \"{link}\"")] // a different own path
    [InlineData("\"{own}x\" \"{link}\"")]
    [InlineData("x\"{own}\" \"{link}\"")]
    public void Refuses_every_other_shape(string template)
    {
        var raw = template.Replace("{own}", Own).Replace("{link}", Link);

        RawCommandLine.TryGetLink(raw, Own, out var link).ShouldBeFalse();
        link.ShouldBe(string.Empty);
    }

    [Fact]
    public void Refuses_null_and_an_empty_own_path()
    {
        RawCommandLine.TryGetLink(null, Own, out _).ShouldBeFalse();
        RawCommandLine.TryGetLink($"\"\" \"{Link}\"", string.Empty, out _).ShouldBeFalse();
    }
}
