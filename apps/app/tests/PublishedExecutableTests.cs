using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Shouldly;
using Xunit;

namespace SessionInsights.App.Tests;

// The file the release ships: SessionInsights.exe published the way package-release.yml publishes it (self-contained,
// win-x64, one trimmed file), then run. Only the verbs that touch nothing are run: the start verb would start the
// user's tasks and open a browser. Windows only: the published runtime is the Windows one.
public sealed class PublishedExecutableTests : IDisposable
{
    // The trimmed single file is about 15 MB today; the bound only catches an untrimmed (about 70 MB) publish.
    private const long MaximumBytes = 40L * 1024 * 1024;

    private static readonly TimeSpan PublishLimit = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan RunLimit = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PauseBetweenDeletes = TimeSpan.FromMilliseconds(500);

    private readonly string output = Path.Combine(Path.GetTempPath(), "si-app-publish-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(output))
        {
            FolderCleanup.Delete(output, pause: () => Thread.Sleep(PauseBetweenDeletes));
        }
    }

    [Fact]
    public void The_published_exe_is_one_trimmed_file_that_lists_its_verbs_and_refuses_the_rest()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The published file is the Windows build.");
        Publish();

        var exe = Path.Combine(output, "SessionInsights.exe");
        File.Exists(exe).ShouldBeTrue();
        new FileInfo(exe).Length.ShouldBeLessThan(MaximumBytes);
        // One file: the publish folder holds the exe and its symbols, and no runtime next to it.
        Directory.GetFiles(output).Select(Path.GetFileName).Where(name => !name!.EndsWith(".pdb", StringComparison.Ordinal))
            .ShouldBe(["SessionInsights.exe"]);

        var verbs = Run(exe, "--verbs");
        verbs.ExitCode.ShouldBe(0);
        verbs.Output.ShouldBe("start\n");

        var refused = Run(exe, "stop");
        refused.ExitCode.ShouldBe(2);
        refused.Output.ShouldBeEmpty();

        Run(exe, "start", "extra").ExitCode.ShouldBe(2);
        Run(exe, "-Port", "5180").ExitCode.ShouldBe(2);
    }

    [Fact]
    public void The_project_does_not_let_the_sdk_add_the_build_machines_runtime_identifier()
    {
        var project = File.ReadAllText(Path.Combine(AppFolder(), "SessionInsights.App.csproj"));

        project.ShouldContain("<UseDefaultPublishRuntimeIdentifier>false</UseDefaultPublishRuntimeIdentifier>");
        project.ShouldContain("<AssemblyName>SessionInsights</AssemblyName>");
        project.ShouldContain("<OutputType>WinExe</OutputType>");
        project.ShouldContain("<PublishSingleFile>true</PublishSingleFile>");
        project.ShouldContain("<PublishTrimmed>true</PublishTrimmed>");
    }

    [Fact]
    public void The_lock_file_carries_win_x64_only_like_the_other_projects()
    {
        using var lockFile = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppFolder(), "packages.lock.json")));

        var targets = lockFile.RootElement.GetProperty("dependencies").EnumerateObject().Select(target => target.Name);

        targets.ShouldBe(["net10.0", "net10.0/win-x64"], ignoreOrder: true);
    }

    private static string AppFolder() => Path.Combine(RepositoryRoot(), "apps", "app", "src");

    private static string RepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "SessionInsights.slnx")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? throw new DirectoryNotFoundException("The repository root was not found.");
    }

    private void Publish()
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
            "publish", Path.Combine("apps", "app", "src", "SessionInsights.App.csproj"),
            "--configuration", "Release", "--runtime", "win-x64", "--self-contained", "true", "--output", output,
        })
        {
            info.ArgumentList.Add(argument);
        }

        using var process = Process.Start(info) ?? throw new InvalidOperationException("dotnet did not start.");
        var standardOutput = process.StandardOutput.ReadToEndAsync();
        var standardError = process.StandardError.ReadToEndAsync();
        process.WaitForExit(PublishLimit).ShouldBeTrue("dotnet publish did not finish in time.");
        process.ExitCode.ShouldBe(0, standardOutput.Result + standardError.Result);
    }

    private static (int ExitCode, string Output) Run(string exe, params string[] arguments)
    {
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            WorkingDirectory = Path.GetTempPath(),
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        using var process = Process.Start(info) ?? throw new InvalidOperationException("The executable did not start.");
        var text = process.StandardOutput.ReadToEndAsync();
        process.WaitForExit(RunLimit).ShouldBeTrue();
        return (process.ExitCode, text.Result);
    }
}
