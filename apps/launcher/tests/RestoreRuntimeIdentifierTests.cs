using System.IO;
using System.Linq;
using System.Text.Json;
using Shouldly;
using Xunit;

namespace SessionInsights.Open.Tests;

// CI restores every project in locked mode on Linux. A project that publishes single-file or trimmed makes the SDK add
// the build machine's runtime identifier (linux-x64 there), which no lock file written on Windows carries (NU1004).
public sealed class RestoreRuntimeIdentifierTests
{
    private static string LauncherFolder() => Path.Combine(LinkRuleTests.RepositoryRoot(), "apps", "launcher", "src");

    [Fact]
    public void The_project_does_not_let_the_sdk_add_the_build_machines_runtime_identifier()
    {
        var project = File.ReadAllText(Path.Combine(LauncherFolder(), "SessionInsights.Open.csproj"));

        project.ShouldContain("<UseDefaultPublishRuntimeIdentifier>false</UseDefaultPublishRuntimeIdentifier>");
    }

    [Fact]
    public void The_lock_file_carries_win_x64_only_like_the_backend_projects()
    {
        using var lockFile = JsonDocument.Parse(File.ReadAllText(Path.Combine(LauncherFolder(), "packages.lock.json")));

        var targets = lockFile.RootElement.GetProperty("dependencies").EnumerateObject().Select(target => target.Name);

        targets.ShouldBe(["net10.0", "net10.0/win-x64"], ignoreOrder: true);
    }
}
