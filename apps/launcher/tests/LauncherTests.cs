using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Shouldly;
using Xunit;

namespace SessionInsights.Open.Tests;

public sealed class LauncherTests
{
    private const string AppFolder = @"C:\Users\someone\AppData\Local\SessionInsights";
    private static readonly string Own = Path.Combine(AppFolder, "SessionInsights.Open.exe");
    private static readonly string EntryPoint = Path.Combine(AppFolder, "open-session-insights.ps1");
    private const string SystemDirectory = @"C:\Windows\System32";
    private const string Temp = @"C:\Users\someone\AppData\Local\Temp\";
    private const string Link = "session-insights:open?page=sessions";

    private sealed class Fixture
    {
        public List<ProcessStartInfo> Started { get; } = [];
        public List<string> Probed { get; } = [];
        public bool EntryPointExists { get; set; } = true;
        public bool StartThrows { get; set; }

        public Launcher Create() => new(
            path =>
            {
                Probed.Add(path);
                return EntryPointExists;
            },
            info =>
            {
                if (StartThrows)
                {
                    throw new System.ComponentModel.Win32Exception("no powershell");
                }

                Started.Add(info);
            },
            SystemDirectory,
            Temp);
    }

    private static string Raw(string link) => $"\"{Own}\" \"{link}\"";

    [Fact]
    public void Starts_powershell_with_the_validated_link_as_exactly_one_argument()
    {
        var fixture = new Fixture();

        var exit = fixture.Create().Run([Link], Raw(Link), Own);

        exit.ShouldBe(0);
        var info = fixture.Started.ShouldHaveSingleItem();
        info.FileName.ShouldBe(Path.Combine(SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"));
        info.UseShellExecute.ShouldBeFalse();
        info.CreateNoWindow.ShouldBeTrue();
        info.WindowStyle.ShouldBe(ProcessWindowStyle.Hidden);
        info.WorkingDirectory.ShouldBe(Temp);
        info.Arguments.ShouldBeEmpty();
        info.ArgumentList.ToArray().ShouldBe(
            ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", EntryPoint, Link]);
        info.ArgumentList.ShouldNotContain("-Command");
        info.RedirectStandardInput.ShouldBeFalse();
        info.RedirectStandardOutput.ShouldBeFalse();
        info.RedirectStandardError.ShouldBeFalse();
    }

    [Theory]
    [InlineData(Link)]
    // The only allowed link with a path separator in it.
    [InlineData("session-insights:open?page=session/0f8fad5b-d9cb-469f-a165-70867728950e")]
    public void Resolves_the_entry_point_from_its_own_folder_only(string link)
    {
        var fixture = new Fixture();

        fixture.Create().Run([link], Raw(link), Own);

        fixture.Probed.ShouldBe([EntryPoint]);
        fixture.Started.Single().ArgumentList.Count(argument => argument.Contains("open-session-insights.ps1")).ShouldBe(1);
    }

    [Fact]
    public void A_link_cannot_choose_the_entry_point_or_a_folder()
    {
        var fixture = new Fixture();
        var link = Link + "..";

        var exit = fixture.Create().Run([link], Raw(link), Own);

        exit.ShouldNotBe(0);
        fixture.Probed.ShouldBeEmpty();
        fixture.Started.ShouldBeEmpty();
    }

    [Fact]
    public void A_missing_entry_point_starts_nothing_and_fails()
    {
        var fixture = new Fixture { EntryPointExists = false };

        var exit = fixture.Create().Run([Link], Raw(Link), Own);

        exit.ShouldNotBe(0);
        fixture.Started.ShouldBeEmpty();
    }

    [Fact]
    public void A_start_that_throws_fails_without_an_unhandled_exception()
    {
        var fixture = new Fixture { StartThrows = true };

        fixture.Create().Run([Link], Raw(Link), Own).ShouldNotBe(0);
    }

    [Theory]
    [InlineData("-File")]
    [InlineData("-Command")]
    [InlineData("session-insights:open?page=Sessions")]
    [InlineData("session-insights:open?page=sessions%41")]
    [InlineData("session-insights:open?page=sessions&port=1")]
    [InlineData("session-insights:other?page=sessions")]
    [InlineData("")]
    public void A_rejected_link_starts_nothing_and_fails(string link)
    {
        var fixture = new Fixture();

        var exit = fixture.Create().Run([link], Raw(link), Own);

        exit.ShouldNotBe(0);
        fixture.Started.ShouldBeEmpty();
    }

    [Fact]
    public void No_argument_starts_nothing_and_fails()
    {
        var fixture = new Fixture();

        fixture.Create().Run([], $"\"{Own}\"", Own).ShouldNotBe(0);
        fixture.Started.ShouldBeEmpty();
    }

    [Fact]
    public void An_extra_argument_starts_nothing_and_fails()
    {
        var fixture = new Fixture();

        fixture.Create().Run([Link, "-File"], $"{Raw(Link)} -File", Own).ShouldNotBe(0);
        fixture.Create().Run([Link, "x"], $"{Raw(Link)} \"x\"", Own).ShouldNotBe(0);
        fixture.Started.ShouldBeEmpty();
    }

    [Fact]
    public void A_good_parsed_argument_with_a_bad_raw_command_line_starts_nothing()
    {
        // The parsed array alone looks fine; the raw line carries a second argument or a different shape.
        var fixture = new Fixture();

        fixture.Create().Run([Link], $"\"{Own}\" {Link}", Own).ShouldNotBe(0);
        fixture.Create().Run([Link], $"\"{Own}\" \"{Link}\" -Command calc", Own).ShouldNotBe(0);
        fixture.Create().Run([Link], $"\"C:\\elsewhere\\SessionInsights.Open.exe\" \"{Link}\"", Own).ShouldNotBe(0);
        fixture.Started.ShouldBeEmpty();
    }

    [Fact]
    public void A_parsed_argument_that_differs_from_the_raw_one_starts_nothing()
    {
        var fixture = new Fixture();

        fixture.Create().Run(["session-insights:open?page=settings"], Raw(Link), Own).ShouldNotBe(0);
        fixture.Started.ShouldBeEmpty();
    }

    [Fact]
    public void A_missing_own_path_starts_nothing()
    {
        var fixture = new Fixture();

        fixture.Create().Run([Link], Raw(Link), string.Empty).ShouldNotBe(0);
        fixture.Started.ShouldBeEmpty();
    }
}
