using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Infrastructure.Claude;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

/// <summary>
/// The wiring of the uninstaller branch in <c>Program.cs</c> (issue #658): the apphost is started as the uninstaller starts it, with
/// <c>--remove-claude-protection</c>, and only a refused Claude Code config folder stops it. The rule per name is tested without a
/// process in <c>ClaudeProtectionCommandTests</c>; this level proves only that the top-level statements call it. The test process's own
/// environment is never changed, so no collection is needed.
/// </summary>
public sealed class UninstallerModeTests
{
    private static readonly string[] RemovedPrefixes = ["SessionInsights__", "DOTNET_SessionInsights__", "ASPNETCORE_SessionInsights__"];

    private static readonly string[] RemovedNames =
        ["DOTNET_CONTENTROOT", "ASPNETCORE_CONTENTROOT", "CLAUDE_CONFIG_DIR", "COPILOT_HOME", "ASPNETCORE_ENVIRONMENT", "DOTNET_ENVIRONMENT"];

    private static async Task<(int ExitCode, string Output)> RunUninstaller(string temp, Action<System.Collections.Generic.IDictionary<string, string?>> environment)
    {
        var psi = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "SessionInsights.Web.exe"), ClaudeProtectionCommand.Flag)
        {
            WorkingDirectory = temp,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        // Strip by exact prefixes and names, never by "DOTNET_" alone: DOTNET_ROOT is how the apphost finds the runtime on a runner.
        foreach (var key in psi.Environment.Keys.ToList())
        {
            if (RemovedNames.Contains(key, StringComparer.OrdinalIgnoreCase)
                || RemovedPrefixes.Any(prefix => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            {
                psi.Environment.Remove(key);
            }
        }

        psi.Environment["SessionInsights__DataRoot"] = Path.Combine(temp, "data");
        environment(psi.Environment);

        using var process = Process.Start(psi)!;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.CancelAfter(TimeSpan.FromSeconds(60));
        var stdout = process.StandardOutput.ReadToEndAsync(cancellation.Token);
        var stderr = process.StandardError.ReadToEndAsync(cancellation.Token);
        try
        {
            await process.WaitForExitAsync(cancellation.Token);
            return (process.ExitCode, await stdout + await stderr);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
    }

    private static string NewTemp()
    {
        var temp = Path.Combine(Path.GetTempPath(), "si-uninstaller-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(temp, "claude-config"));
        return temp;
    }

    [Fact]
    public async Task UninstallerMode_RefusedCopilotHomeVariable_NotRefused()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows owners and the apphost only.");
        var temp = NewTemp();
        try
        {
            var (exitCode, output) = await RunUninstaller(temp, environment =>
            {
                environment["SessionInsights__ClaudeConfigDir"] = Path.Combine(temp, "claude-config");
                environment["COPILOT_HOME"] = Environment.SystemDirectory;
            });

            // Past the gate, into Run, which skips the removal because this is not an installed copy: not refused, nothing proved about a removal.
            exitCode.ShouldBe(ClaudeProtectionCommand.Done);
            output.ShouldContain("Claude Code settings: skipped, this is not an installed copy.");
            output.ShouldNotContain(@":\");
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    [Fact]
    public async Task UninstallerMode_RefusedClaudeConfigDirVariable_Refused()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows owners and the apphost only.");
        var temp = NewTemp();
        try
        {
            var (exitCode, output) = await RunUninstaller(temp, environment => environment["CLAUDE_CONFIG_DIR"] = Environment.SystemDirectory);

            exitCode.ShouldBe(ClaudeProtectionCommand.NotRemoved);
            output.ShouldBe(ClaudeProtectionCommand.RefusedText + Environment.NewLine);
            output.ShouldNotContain(@":\");
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }
}
