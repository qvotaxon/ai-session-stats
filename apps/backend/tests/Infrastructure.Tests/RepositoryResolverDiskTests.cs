using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Abstractions;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Sessions;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests;

/// <summary>
/// What the file-system abstraction cannot show, on a real disk: local links keep working, and a real link to a share is refused.
/// Windows only.
/// </summary>
public sealed class RepositoryResolverDiskTests : IDisposable
{
    // Full path: a temporary folder can be named in 8.3 form, which the resolver expands.
    private readonly string root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "si-repo-" + Guid.NewGuid().ToString("N")));
    private readonly List<string> junctions = [];
    private readonly IFileSystem fs = new FileSystem();

    public RepositoryResolverDiskTests() => Assert.SkipUnless(OperatingSystem.IsWindows(), "Junctions are Windows only.");

    public void Dispose()
    {
        foreach (var junction in junctions)
        {
            if (new DirectoryInfo(junction).LinkTarget is not null)
            {
                Directory.Delete(junction); // the junction only; never its target
            }
        }

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private string Folder(params string[] parts) => Directory.CreateDirectory(Path.Combine([root, .. parts])).FullName;

    private string Junction(string link, string target)
    {
        junctions.Add(link);
        var start = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        };
        using var process = Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        process.ExitCode.ShouldBe(0, "the junction could not be made");
        return link;
    }

    private RepositoryIdentity? Resolve(string folder) => new RepositoryResolver(fs, SessionLinkGuard.OnDisk(fs)).Resolve(folder);

    private string GitDirectory(params string[] parts)
    {
        var path = Folder(parts);
        File.WriteAllText(Path.Combine(path, "HEAD"), "ref: refs/heads/main\n");
        return path;
    }

    [Fact]
    public void Resolve_GitdirThroughALocalJunction_IsFollowed()
    {
        GitDirectory("main", ".git");
        var gitDirectory = GitDirectory("main", ".git", "worktrees", "two");
        File.WriteAllText(Path.Combine(gitDirectory, "commondir"), "../..\n");
        var alias = Junction(Path.Combine(root, "alias"), Path.Combine(root, "main"));
        var worktree = Folder("two");
        File.WriteAllText(Path.Combine(worktree, ".git"), $"gitdir: {alias.Replace('\\', '/')}/.git/worktrees/two\n");

        Resolve(worktree).ShouldBe(new RepositoryIdentity(Path.Combine(alias, ".git"), isRepository: true));
    }

    [Fact]
    public void Resolve_GitFileIsALocalSymbolicLink_IsFollowed()
    {
        var gitDirectory = GitDirectory("store");
        var file = Path.Combine(Folder("files"), "dotgit");
        File.WriteAllText(file, $"gitdir: {gitDirectory.Replace('\\', '/')}\n");
        var link = Path.Combine(Folder("checkout"), ".git");
        try
        {
            File.CreateSymbolicLink(link, file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Skip("This account may not make file links.");
        }

        Resolve(Path.GetDirectoryName(link)!).ShouldBe(new RepositoryIdentity(gitDirectory, isRepository: true));
    }

    [Fact]
    public void Resolve_GitFolderIsALinkToOwnMachineShare_GivesTheFolder()
    {
        var store = GitDirectory("store");
        // The store as seen through the administrative share of this machine, which exists without setup.
        var drive = Path.GetPathRoot(store)!;
        var share = $@"\\localhost\{drive[0]}$\{store[drive.Length..]}";
        Assert.SkipUnless(Directory.Exists(share), "The administrative share of this machine cannot be opened.");
        var checkout = Folder("checkout");
        var link = Path.Combine(checkout, ".git");
        try
        {
            Directory.CreateSymbolicLink(link, share);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Skip("A directory symbolic link cannot be made without the privilege for it.");
        }

        junctions.Add(link); // removed like a junction: the link only

        Resolve(checkout).ShouldBe(new RepositoryIdentity(checkout, isRepository: false));
    }

    [Fact]
    public void Resolve_GitFolderIsALocalJunction_IsFollowed()
    {
        var store = GitDirectory("store");
        var checkout = Folder("checkout");
        var link = Junction(Path.Combine(checkout, ".git"), store);

        Resolve(checkout).ShouldBe(new RepositoryIdentity(link, isRepository: true));
    }
}
