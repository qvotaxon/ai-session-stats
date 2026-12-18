using System;
using System.Diagnostics;
using System.IO;
using Shouldly;
using Xunit;

namespace SessionInsights.Open.Tests;

// Runs the real built executable with arguments it must refuse. Every case ends before the lock, the listener lookup and
// the browser start, so no page opens. An accepted link is covered through the injected seams in ClickPathTests.
// Windows only: the command line is read from Windows itself.
public sealed class BuiltExecutableTests : IDisposable
{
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
    }

    public void Dispose()
    {
        if (Directory.Exists(appFolder))
        {
            Directory.Delete(appFolder, recursive: true);
        }
    }

    [Theory]
    [InlineData("\"-File\"")]
    [InlineData("\"session-insights:open?page=sessions%41\"")]
    [InlineData("\"session-insights:open?page=Sessions\"")]
    [InlineData("session-insights:open?page=settings")]
    [InlineData("\"session-insights:open?page=settings\" \"extra\"")]
    [InlineData("\"session-insights:open?page=settings\" -File")]
    [InlineData("")]
    public void A_rejected_command_line_exits_with_one_and_opens_nothing(string arguments)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The command line is read from Windows.");

        RunExecutable(arguments).ShouldBe(1);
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
