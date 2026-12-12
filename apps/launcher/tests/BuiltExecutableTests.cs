using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Shouldly;
using Xunit;

namespace SessionInsights.Open.Tests;

// Runs the real built executable against a scratch app folder whose entry point is a stub that records what it was given.
// Windows only: the launcher starts the system Windows PowerShell.
public sealed class BuiltExecutableTests : IDisposable
{
    private const string Link = "session-insights:open?page=settings";
    private readonly string appFolder = Path.Combine(Path.GetTempPath(), "si-open-" + Guid.NewGuid().ToString("N"));

    public BuiltExecutableTests()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Directory.CreateDirectory(appFolder);
        var built = BuiltFolder();
        foreach (var file in Directory.GetFiles(built))
        {
            File.Copy(file, Path.Combine(appFolder, Path.GetFileName(file)));
        }

        File.WriteAllText(
            Path.Combine(appFolder, "open-session-insights.ps1"),
            "[System.IO.File]::WriteAllLines((Join-Path $PSScriptRoot 'recorded.txt'), [string[]] (@($args.Count) + $args))\n");
    }

    public void Dispose()
    {
        if (Directory.Exists(appFolder))
        {
            Directory.Delete(appFolder, recursive: true);
        }
    }

    [Fact]
    public void Hands_the_validated_link_to_the_entry_point_as_the_only_argument()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows PowerShell only.");

        var exit = RunExecutable($"\"{Link}\"");

        exit.ShouldBe(0);
        WaitForRecord().ShouldBe(["1", Link]);
    }

    [Fact]
    public void A_space_after_the_last_quote_is_ignored()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows PowerShell only.");

        RunExecutable($"\"{Link}\" ").ShouldBe(0);
        WaitForRecord().ShouldBe(["1", Link]);
    }

    [Theory]
    [InlineData("\"-File\"")]
    [InlineData("\"session-insights:open?page=sessions%41\"")]
    [InlineData("\"session-insights:open?page=Sessions\"")]
    [InlineData("session-insights:open?page=settings")]
    [InlineData("\"session-insights:open?page=settings\" \"extra\"")]
    [InlineData("\"session-insights:open?page=settings\" -File")]
    [InlineData("")]
    public void A_rejected_command_line_starts_nothing_and_exits_non_zero(string arguments)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows PowerShell only.");

        RunExecutable(arguments).ShouldNotBe(0);

        Thread.Sleep(1500);
        File.Exists(Path.Combine(appFolder, "recorded.txt")).ShouldBeFalse();
    }

    [Fact]
    public void A_missing_entry_point_exits_non_zero()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows PowerShell only.");
        File.Delete(Path.Combine(appFolder, "open-session-insights.ps1"));

        RunExecutable($"\"{Link}\"").ShouldNotBe(0);
    }

    private int RunExecutable(string arguments)
    {
        // The arguments string is passed as typed, so the process sees the registered form: "<exe>" "<link>".
        var info = new ProcessStartInfo(Path.Combine(appFolder, "SessionInsights.Open.exe"), arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = appFolder,
        };
        using var process = Process.Start(info) ?? throw new InvalidOperationException("The executable did not start.");
        process.WaitForExit(30_000).ShouldBeTrue();
        return process.ExitCode;
    }

    private string[] WaitForRecord()
    {
        var path = Path.Combine(appFolder, "recorded.txt");
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var lines = File.ReadAllLines(path);
                if (lines.Length > 0)
                {
                    return lines;
                }
            }
            catch (IOException)
            {
                // Not written yet, or still being written.
            }

            Thread.Sleep(200);
        }

        throw new TimeoutException("The stub entry point recorded nothing.");
    }

    private static string BuiltFolder()
    {
        // The apphost is only copied next to the referencing project's output on some SDK versions, so look next to the
        // launcher's own build output as well.
        var candidates = new[]
        {
            AppContext.BaseDirectory,
            Path.Combine(LinkRuleTests.RepositoryRoot(), "apps", "launcher", "src", "bin", ConfigurationName(), "net10.0"),
        };
        foreach (var candidate in candidates)
        {
            if (File.Exists(Path.Combine(candidate, "SessionInsights.Open.exe")))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException("The built SessionInsights.Open.exe was not found.");
    }

    private static string ConfigurationName() =>
        AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Debug{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
            ? "Debug"
            : "Release";
}
