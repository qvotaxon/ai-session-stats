using System.IO;
using Shouldly;
using Xunit;

namespace SessionInsights.App.Tests;

// The verb rule and the entry point: a refused verb has no side effect, and --verbs lists exactly the supported verbs.
public sealed class VerbTests
{
    // The arguments as one line, split on spaces ("" is no argument); the empty string argument has its own row below.
    [Theory]
    [InlineData("", "Start")]
    [InlineData("start", "Start")]
    [InlineData("--verbs", "ListVerbs")]
    [InlineData("START", "Refused")]
    [InlineData("Start", "Refused")]
    [InlineData("tray", "Refused")]
    [InlineData("stop", "Refused")]
    [InlineData("-Port 5180", "Refused")]
    [InlineData("-Detached", "Refused")]
    [InlineData("--port", "Refused")]
    [InlineData("--VERBS", "Refused")]
    [InlineData("start extra", "Refused")]
    [InlineData("start --verbs", "Refused")]
    [InlineData("--verbs start", "Refused")]
    public void The_arguments_decide_the_verb(string line, string expected)
    {
        var args = line.Length == 0 ? [] : line.Split(' ');

        Verbs.Parse(args).ToString().ShouldBe(expected);
    }

    [Fact]
    public void An_empty_argument_is_refused()
    {
        Verbs.Parse([""]).ShouldBe(VerbKind.Refused);
    }

    [Fact]
    public void This_release_supports_the_start_verb_only()
    {
        Verbs.Supported.ShouldBe(["start"]);
    }

    [Fact]
    public void The_refusal_has_its_own_fixed_non_zero_exit_code()
    {
        Verbs.RefusedExitCode.ShouldBe(2);
        Verbs.Done.ShouldBe(0);
        Verbs.Failed.ShouldBe(1);
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("-Port")]
    [InlineData("start extra")]
    [InlineData("--verbs extra")]
    public void An_unknown_verb_or_option_returns_the_fixed_code_and_has_no_side_effect(string argument)
    {
        var started = 0;
        using var output = new StringWriter();

        var code = Entry.Run(argument.Split(' '), output, () => { started++; return 0; });

        code.ShouldBe(Verbs.RefusedExitCode);
        started.ShouldBe(0);
        output.ToString().ShouldBeEmpty();
    }

    [Fact]
    public void The_verb_list_prints_exactly_the_supported_verbs_and_does_nothing_else()
    {
        var started = 0;
        using var output = new StringWriter();

        var code = Entry.Run(["--verbs"], output, () => { started++; return 0; });

        code.ShouldBe(0);
        started.ShouldBe(0);
        output.ToString().ShouldBe("start\n");
    }

    [Theory]
    [InlineData("")]
    [InlineData("start")]
    public void Start_runs_the_launcher_and_returns_its_exit_code(string line)
    {
        var args = line.Length == 0 ? [] : line.Split(' ');
        using var output = new StringWriter();

        Entry.Run(args, output, () => 7).ShouldBe(7);

        output.ToString().ShouldBeEmpty();
    }
}
