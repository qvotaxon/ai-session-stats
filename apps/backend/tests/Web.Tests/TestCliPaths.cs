using System;
using System.IO;
using SessionInsights.Web.Tests;
using Xunit;

[assembly: AssemblyFixture(typeof(CliPathsPointNowhere))]

namespace SessionInsights.Web.Tests;

/// <summary>
/// Points both CLI paths at files that do not exist, for the whole test process and before any host is built, and puts the earlier
/// values back when all tests are done (issue #770). The defaults are bare names, which the executable locator searches for, and a
/// host runs the harness update check as soon as it starts. A full path skips the search. A test that needs a CLI substitutes the
/// process runner or the locator.
/// </summary>
public sealed class CliPathsPointNowhere : IDisposable
{
    private const string Claude = "SessionInsights__ClaudeCliPath";
    private const string Copilot = "SessionInsights__CopilotCliPath";
    private readonly string? claude = Environment.GetEnvironmentVariable(Claude);
    private readonly string? copilot = Environment.GetEnvironmentVariable(Copilot);

    public CliPathsPointNowhere()
    {
        var folder = Path.Combine(Path.GetTempPath(), "si-no-cli-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable(Claude, Path.Combine(folder, "claude"));
        Environment.SetEnvironmentVariable(Copilot, Path.Combine(folder, "copilot"));
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(Claude, claude);
        Environment.SetEnvironmentVariable(Copilot, copilot);
    }
}
