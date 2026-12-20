using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Shouldly;
using Xunit;

namespace SessionInsights.StatusLine.Tests;

// Every test that publishes or builds a project lives in this one collection, which xUnit runs alone: they publish or build
// the same projects (later steps of #537 add the stamp tests that build the Web project), and parallel runs would share
// obj. A publish passes only --runtime, --self-contained and --output, never OutDir or IntermediateOutputPath, which would
// flow into the projects it references. This is the collection definition; the tests opt in with [Collection].
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PublishedBuildsCollection
{
    public const string Name = "PublishedBuilds";
}

// The file the release ships: SessionInsights.StatusLine.exe published the way package-release.yml will publish it
// (self-contained, win-x64, one trimmed file), then run (ADR-0028, Solution 10). The exe touches only the data root it is
// given, so unlike the app executable all its paths can be run. Windows only: the published runtime is the Windows one.
[Collection(PublishedBuildsCollection.Name)]
public sealed class PublishedExecutableTests : IDisposable
{
    // The trimmed single file is about 13 MB today (the runtime is in it); an untrimmed self-contained one is about 70 MB. The bound only catches an untrimmed publish.
    private const long MaximumBytes = 25L * 1024 * 1024;

    private static readonly TimeSpan PublishLimit = TimeSpan.FromMinutes(10);

    private readonly string output = Path.Combine(Path.GetTempPath(), "si-statusline-publish-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(output))
        {
            Directory.Delete(output, recursive: true);
        }
    }

    [Fact]
    public void The_published_exe_is_one_trimmed_file_without_trim_warnings_that_writes_and_refuses_quietly()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The published file is the Windows build.");
        var publishText = Publish();

        // A trim or single-file analysis warning (IL2026, IL3000 ...) means the trimmed file may not behave like the built one.
        publishText.ShouldNotContain("warning IL");
        var exe = Path.Combine(output, "SessionInsights.StatusLine.exe");
        File.Exists(exe).ShouldBeTrue();
        new FileInfo(exe).Length.ShouldBeLessThan(MaximumBytes);
        // One file: the publish folder holds the exe and its symbols, and no runtime next to it.
        Directory.GetFiles(output).Select(Path.GetFileName).Where(name => !name!.EndsWith(".pdb", StringComparison.Ordinal))
            .ShouldBe(["SessionInsights.StatusLine.exe"]);

        using var root = new TempRoot();
        root.SeedAllowance();

        var written = StatusLineProcess.Run(exe, root, Encoding.UTF8.GetBytes("{\"rate_limits\":{\"five_hour\":{\"used_percentage\":10,\"resets_at\":1795000000}}}"));
        written.ExitCode.ShouldBe(0);
        written.Output.ShouldBeEmpty();
        written.Error.ShouldBeEmpty();
        using (var file = JsonDocument.Parse(root.ReadAllowance()!))
        {
            file.RootElement.GetProperty("fiveHour").GetProperty("resetsAt").GetString().ShouldBe("2026-11-18T11:06:40.0000000+00:00");
        }

        root.SeedAllowance();
        var refused = StatusLineProcess.Run(exe, root, Encoding.UTF8.GetBytes("{\"rate_limits\":{\"five_hour\":{\"used_percentage\":100.1}}}"));
        refused.ExitCode.ShouldNotBe(0);
        refused.Output.ShouldBeEmpty();
        refused.Error.ShouldBeEmpty();
        root.ReadAllowance().ShouldBe(TempRoot.Sentinel);

        var malformed = StatusLineProcess.Run(exe, root, Encoding.UTF8.GetBytes("{\"rate_limits\":"));
        malformed.ExitCode.ShouldNotBe(0);
        malformed.Output.ShouldBeEmpty();
        malformed.Error.ShouldBeEmpty();

        var withArgument = StatusLineProcess.Run(exe, root, Encoding.UTF8.GetBytes("{}"), "extra");
        withArgument.ExitCode.ShouldBe(2);
        withArgument.Output.ShouldBeEmpty();
        withArgument.Error.ShouldBeEmpty();
        root.ReadAllowance().ShouldBe(TempRoot.Sentinel);
    }

    [Fact]
    public void The_project_does_not_let_the_sdk_add_the_build_machines_runtime_identifier()
    {
        var project = File.ReadAllText(Path.Combine(StatusLineFolder(), "SessionInsights.StatusLine.csproj"));

        project.ShouldContain("<UseDefaultPublishRuntimeIdentifier>false</UseDefaultPublishRuntimeIdentifier>");
        project.ShouldContain("<OutputType>Exe</OutputType>");
        project.ShouldContain("<PublishSingleFile>true</PublishSingleFile>");
        project.ShouldContain("<PublishTrimmed>true</PublishTrimmed>");
        project.ShouldContain("<InvariantGlobalization>true</InvariantGlobalization>");
    }

    [Fact]
    public void The_lock_file_carries_win_x64_only_like_the_other_projects()
    {
        using var lockFile = JsonDocument.Parse(File.ReadAllText(Path.Combine(StatusLineFolder(), "packages.lock.json")));

        var targets = lockFile.RootElement.GetProperty("dependencies").EnumerateObject().Select(target => target.Name);

        targets.ShouldBe(["net10.0", "net10.0/win-x64"], ignoreOrder: true);
    }

    private static string StatusLineFolder() => Path.Combine(RepositoryRoot(), "apps", "statusline", "src");

    private static string RepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "SessionInsights.slnx")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? throw new DirectoryNotFoundException("The repository root was not found.");
    }

    // The publish the packaging job runs, RID-specific as in the app executable's test. Returns what dotnet printed.
    private string Publish()
    {
        var info = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = RepositoryRoot(),
        };
        foreach (var argument in new[]
        {
            "publish", Path.Combine("apps", "statusline", "src", "SessionInsights.StatusLine.csproj"),
            "--configuration", "Release", "--runtime", "win-x64", "--self-contained", "true", "--output", output,
        })
        {
            info.ArgumentList.Add(argument);
        }

        using var process = Process.Start(info) ?? throw new InvalidOperationException("dotnet did not start.");
        var standardOutput = process.StandardOutput.ReadToEndAsync();
        var standardError = process.StandardError.ReadToEndAsync();
        process.WaitForExit(PublishLimit).ShouldBeTrue("dotnet publish did not finish in time.");
        var text = standardOutput.Result + standardError.Result;
        process.ExitCode.ShouldBe(0, text);
        return text;
    }
}
