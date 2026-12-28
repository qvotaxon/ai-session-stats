using System;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using SessionInsights.Application.Common;
using SessionInsights.Application.Sessions;
using SessionInsights.Application.Snapshots;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Sessions;
using Xunit;
using static SessionInsights.Infrastructure.Tests.TestSupport;

namespace SessionInsights.Infrastructure.Tests;

/// <summary>The fixtures hold what git writes: a <c>.git</c> file with forward slashes and a <c>commondir</c> of <c>../..</c>.</summary>
public sealed class RepositoryResolverTests
{
    private const string Main = @"C:\my work\demo";
    private const string Common = @"C:\my work\demo\.git";
    private const string ClaudeWorktree = @"C:\my work\demo\.claude\worktrees\one";
    private const string CopilotWorktree = @"C:\my work\demo.worktrees\two";

    private const string MappedRoot = @"Z:\";
    private const string Share = @"\\elsewhere\share";

    private readonly MockFileSystem fs = new();

    private RepositoryResolver Resolver =>
        new(fs, new SessionLinkGuard(fs, _ => OwnFolderResult.Own, root => root == MappedRoot));

    private void DirectoryLink(string path, string target)
    {
        fs.Directory.CreateDirectory(fs.Path.GetDirectoryName(path)!);
        fs.Directory.CreateSymbolicLink(path, target);
    }

    // Links are made in the file-system abstraction, so that these run on every account. A real link to a share needs a privilege:
    // RepositoryResolverDiskTests tries one and skips without it.
    [Theory]
    [InlineData(Share + @"\repo.git")]
    [InlineData(@"\\?\UNC\elsewhere\share\repo.git")]
    [InlineData(MappedRoot + "repo.git")]
    public void Resolve_GitFolderIsALinkToTheNetwork_GivesTheFolder(string target)
    {
        GitDirectory(Common);
        GitDirectory(Share + @"\repo.git");
        GitDirectory(MappedRoot + "repo.git");
        var inside = $@"{Main}\downloaded";
        DirectoryLink($@"{inside}\.git", target);

        Resolver.Resolve(inside).ShouldBe(Folder(inside));
    }

    [Fact]
    public void Resolve_GitFileIsALinkToTheNetwork_GivesTheFolder()
    {
        GitDirectory(Common);
        GitDirectory(@"C:\stray");
        fs.AddFile(Share + @"\dotgit", new MockFileData("gitdir: C:/stray\n"));
        var inside = $@"{Main}\downloaded";
        fs.AddDirectory(inside);
        fs.File.CreateSymbolicLink($@"{inside}\.git", Share + @"\dotgit");

        Resolver.Resolve(inside).ShouldBe(Folder(inside));
    }

    [Theory]
    [InlineData("gitdir")]
    [InlineData("commondir")]
    public void Resolve_LinkOnTheWayToATargetLeadsToTheNetwork_GivesTheFolder(string through)
    {
        GitDirectory(Common);
        GitDirectory(Share + @"\repo.git");
        DirectoryLink(@"C:\links\out", Share);
        var inside = $@"{Main}\downloaded";
        if (through == "gitdir")
        {
            DotGitFile(inside, "gitdir: C:/links/out/repo.git\n");
        }
        else
        {
            GitDirectory(@"C:\stray");
            fs.AddFile(@"C:\stray\commondir", new MockFileData("C:/links/out/repo.git\n"));
            DotGitFile(inside, "gitdir: C:/stray\n");
        }

        Resolver.Resolve(inside).ShouldBe(Folder(inside));
    }

    // Local links that keep working are proven on a real disk, in RepositoryResolverDiskTests: the abstraction does not follow them.
    private static RepositoryIdentity Repository(string path) => new(path, isRepository: true);

    private static RepositoryIdentity Folder(string path) => new(path, isRepository: false);

    private static string Forward(string path) => path.Replace('\\', '/');

    private void GitDirectory(string path)
    {
        fs.AddDirectory(path);
        fs.AddFile($@"{path}\HEAD", new MockFileData("ref: refs/heads/main\n"));
    }

    private void DotGitFile(string folder, string content)
    {
        fs.AddDirectory(folder);
        fs.AddFile($@"{folder}\.git", new MockFileData(content));
    }

    private void Worktree(string folder, string name, string common = Common)
    {
        var gitDirectory = $@"{common}\worktrees\{name}";
        GitDirectory(gitDirectory);
        fs.AddFile($@"{gitDirectory}\commondir", new MockFileData("../..\n"));
        DotGitFile(folder, $"gitdir: {Forward(gitDirectory)}\n");
    }

    [Fact]
    public void Resolve_MainCheckoutAndTwoWorktrees_GivesOneIdentity()
    {
        GitDirectory(Common);
        Worktree(ClaudeWorktree, "one");
        Worktree(CopilotWorktree, "two");

        Resolver.Resolve(Main).ShouldBe(Repository(Common));
        Resolver.Resolve(ClaudeWorktree).ShouldBe(Repository(Common));
        Resolver.Resolve(@"c:\my work\demo.worktrees\two").ShouldBe(Repository(Common));
    }

    [Fact]
    public void Resolve_SubfolderOfCheckoutAndWorktree_GivesTheSameIdentity()
    {
        GitDirectory(Common);
        Worktree(CopilotWorktree, "two");
        fs.AddDirectory($@"{Main}\src\deep");
        fs.AddDirectory($@"{CopilotWorktree}\src\deep");

        Resolver.Resolve($@"{Main}\src\deep").ShouldBe(Repository(Common));
        Resolver.Resolve($@"{CopilotWorktree}\src\deep").ShouldBe(Repository(Common));
    }

    [Fact]
    public void Resolve_RelativeGitdir_IsTakenFromTheFolderThatHoldsTheFile()
    {
        GitDirectory(Common);
        Worktree(CopilotWorktree, "two");
        fs.AddFile($@"{CopilotWorktree}\.git", new MockFileData("gitdir: ../../demo/.git/worktrees/two\n"));

        Resolver.Resolve(CopilotWorktree).ShouldBe(Repository(Common));
    }

    [Fact]
    public void Resolve_TwoRepositories_GivesTwoIdentities()
    {
        GitDirectory(Common);
        GitDirectory(@"C:\my work\other\.git");

        Resolver.Resolve(Main).ShouldNotBe(Resolver.Resolve(@"C:\my work\other"));
    }

    [Fact]
    public void Resolve_Submodule_GivesItsOwnGitDirectory()
    {
        GitDirectory(Common);
        GitDirectory($@"{Common}\modules\lib");
        DotGitFile($@"{Main}\lib", "gitdir: ../.git/modules/lib\n");

        Resolver.Resolve($@"{Main}\lib").ShouldBe(Repository($@"{Common}\modules\lib"));
    }

    [Theory]
    [InlineData(@"C:\notes\today")]
    [InlineData(@"C:\notes\today\")]
    public void Resolve_FolderOutsideARepository_GivesTheFolder(string folder)
    {
        fs.AddDirectory(@"C:\notes\today");

        Resolver.Resolve(folder).ShouldBe(Folder(@"C:\notes\today"));
    }

    private void Broken(string folder, string kind)
    {
        switch (kind)
        {
            case "empty folder":
                fs.AddDirectory($@"{folder}\.git");
                break;
            case "missing target":
                DotGitFile(folder, "gitdir: C:/nowhere/.git/worktrees/x\n");
                break;
            case "no gitdir line":
                DotGitFile(folder, "something else\n");
                break;
            case "missing common directory":
                GitDirectory(@"C:\stray");
                fs.AddFile(@"C:\stray\commondir", new MockFileData("../nowhere\n"));
                DotGitFile(folder, "gitdir: C:/stray\n");
                break;
            default:
                GitDirectory(@"C:\stray");
                DotGitFile(folder, "gitdir: C:/stray\n" + new string('x', 70_000));
                break;
        }
    }

    [Theory]
    [InlineData("empty folder")]
    [InlineData("missing target")]
    [InlineData("no gitdir line")]
    [InlineData("missing common directory")]
    [InlineData("too large")]
    public void Resolve_GitThatLeadsNowhere_GivesTheParentRepositoryElseTheFolder(string kind)
    {
        GitDirectory(Common);
        var inside = $@"{Main}\left\over";
        fs.AddDirectory(inside);
        Broken(inside, kind);
        fs.AddDirectory(@"C:\alone");
        Broken(@"C:\alone", kind);

        Resolver.Resolve(inside).ShouldBe(Repository(Common));
        Resolver.Resolve(@"C:\alone").ShouldBe(Folder(@"C:\alone"));
    }

    [Fact]
    public void Resolve_LeftoverWorktreeWithoutGit_GivesTheMainRepository()
    {
        GitDirectory(Common);
        fs.AddDirectory(ClaudeWorktree);

        Resolver.Resolve(ClaudeWorktree).ShouldBe(Repository(Common));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(@"relative\folder")]
    [InlineData(@"\rooted-without-drive")]
    [InlineData(@"C:\gone")]
    public void Resolve_NoUsableFolder_GivesNull(string? folder)
    {
        fs.AddDirectory(@"relative\folder");

        Resolver.Resolve(folder).ShouldBeNull();
    }

    [Fact]
    public void Resolve_FolderDeletedAfterwards_GivesNull()
    {
        GitDirectory(Common);
        Worktree(CopilotWorktree, "two");
        Resolver.Resolve(CopilotWorktree).ShouldNotBeNull();

        fs.Directory.Delete(CopilotWorktree, recursive: true);

        Resolver.Resolve(CopilotWorktree).ShouldBeNull();
    }

    [Theory]
    [InlineData("C:/bad\0path")]
    [InlineData("//elsewhere/share/repo.git")]
    [InlineData(@"\\elsewhere\share\repo.git")]
    [InlineData(@"\??\UNC\elsewhere\share\repo.git")]
    public void Resolve_RefusedTarget_GivesTheFolderAndStopsSearching(string target)
    {
        GitDirectory(Common);
        GitDirectory(@"\\elsewhere\share\repo.git");
        var inside = $@"{Main}\downloaded";
        DotGitFile(inside, $"gitdir: {target}\n");

        Resolver.Resolve(inside).ShouldBe(Folder(inside));
    }

    [Fact]
    public void Resolve_RefusedCommonDirectory_GivesTheFolder()
    {
        GitDirectory(Common);
        GitDirectory(@"\\elsewhere\share\repo.git");
        GitDirectory(@"C:\stray");
        fs.AddFile(@"C:\stray\commondir", new MockFileData("//elsewhere/share/repo.git\n"));
        var inside = $@"{Main}\downloaded";
        DotGitFile(inside, "gitdir: C:/stray\n");

        Resolver.Resolve(inside).ShouldBe(Folder(inside));
    }

    [Fact]
    public void Resolve_GitFileThatCannotBeOpened_GivesTheFolder()
    {
        GitDirectory(Common);
        var inside = $@"{Main}\locked";
        DotGitFile(inside, "gitdir: C:/stray\n");
        fs.GetFile($@"{inside}\.git").AllowedFileShare = FileShare.None;

        Resolver.Resolve(inside).ShouldBe(Folder(inside));
    }

    [Fact]
    public void Resolve_TargetOnAnotherShareThanTheFolder_GivesTheFolder()
    {
        GitDirectory(@"\\hosta\share\repo\.git");
        GitDirectory(@"\\hostb\share\repo.git");
        var inside = @"\\hosta\share\repo\downloaded";
        DotGitFile(inside, "gitdir: //hostb/share/repo.git\n");

        Resolver.Resolve(inside).ShouldBe(Folder(inside));
    }

    [Fact]
    public void Resolve_TargetOnTheShareOfTheFolder_IsFollowed()
    {
        GitDirectory(@"\\hosta\share\repo.git");
        var inside = @"\\hosta\share\checkout";
        DotGitFile(inside, "gitdir: //hosta/share/repo.git\n");

        Resolver.Resolve(inside).ShouldBe(Repository(@"\\hosta\share\repo.git"));
    }

    [Fact]
    public void Resolve_Worktree_ChangesNoFile()
    {
        GitDirectory(Common);
        Worktree(CopilotWorktree, "two");
        var before = fs.AllFiles.Order().Select(file => (file, fs.File.ReadAllText(file))).ToList();

        Resolver.Resolve(CopilotWorktree);

        fs.AllFiles.Order().Select(file => (file, fs.File.ReadAllText(file))).ToList().ShouldBe(before);
    }

    [Fact]
    public void AddInfrastructure_RegistersTheResolver()
    {
        var services = new ServiceCollection().AddInfrastructure();

        services.ShouldContain(d => d.ServiceType == typeof(IRepositoryResolver) && d.ImplementationType == typeof(RepositoryResolver));
    }

    [Theory]
    [InlineData("claude")]
    [InlineData("copilot")]
    public void Resolve_CwdReadFromATranscript_GivesTheRepository(string source)
    {
        GitDirectory(Common);
        Worktree(CopilotWorktree, "two");
        var id = NewId();
        var cwd = CopilotWorktree.Replace(@"\", @"\\");
        ISessionSourceReader reader;
        if (source == "claude")
        {
            WriteLines(fs, $@"{ClaudeRoot}\proj\{id}.jsonl", [
                $$$"""{"type":"user","timestamp":"{{{Ts(0)}}}","cwd":"{{{cwd}}}","origin":{"kind":"human"},"message":{"role":"user","content":"hello"}}"""]);
            reader = new ClaudeSessionReader(fs, Options(), NullLogger<ClaudeSessionReader>.Instance, TimeProvider.System, new ContributionIdBuilder());
        }
        else
        {
            WriteLines(fs, $@"{CopilotRoot}\{id}\events.jsonl", [Json("user.message", Ts(0), """{"content":"hello"}""")]);
            fs.AddFile($@"{CopilotRoot}\{id}\workspace.yaml", new MockFileData($"id: x\ncwd: {CopilotWorktree}\ncreated_at: {Ts(0)}\n"));
            reader = new CopilotSessionReader(fs, Options(), NullLogger<CopilotSessionReader>.Instance, TimeProvider.System, new ContributionIdBuilder());
        }

        var session = reader.Parse(reader.Discover().Single(g => g.SessionId == id), Now)!;

        Resolver.Resolve(session.Cwd).ShouldBe(Repository(Common));
    }
}
