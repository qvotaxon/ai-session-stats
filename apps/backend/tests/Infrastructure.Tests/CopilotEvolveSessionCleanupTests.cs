using System;
using System.IO;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using System.Reflection;
using System.Threading;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Reports;
using SessionInsights.Infrastructure.Sessions;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.TestSupport;

namespace SessionInsights.Infrastructure.Tests;

public sealed class CopilotEvolveSessionCleanupTests
{
    private const string Home = @"C:\data\copilot-home";
    private const string StateRoot = Home + @"\session-state";
    private const string DigestText = "secret digest text";

    private readonly MockFileSystem fs = new();
    private readonly ListLogger<CopilotEvolveSessionCleanup> logger = new();
    private readonly IOptions<SessionInsightsOptions> options = Options();

    public CopilotEvolveSessionCleanupTests() => options.Value.CopilotHome = Home;

    private CopilotEvolveSessionCleanup Create(IFileSystem? system = null) => new(system ?? fs, options, logger);

    private string AddSession(string? id = null, string? cwd = null, string? yaml = null, bool withWorkspace = true, string? stateRoot = null)
    {
        id ??= NewId();
        var folder = $@"{stateRoot ?? StateRoot}\{id}";
        fs.AddDirectory(folder);
        fs.AddFile($@"{folder}\events.jsonl", new MockFileData("{}"));
        if (withWorkspace)
        {
            var text = yaml ?? $"id: {id}\ncwd: '{cwd ?? SkillAnalysisActivity.WorkingDirectory}'\nname: {DigestText}\nsummary: {DigestText}\n";
            fs.AddFile($@"{folder}\workspace.yaml", new MockFileData(text));
        }

        return id;
    }

    private bool SessionExists(string id) => fs.Directory.Exists($@"{StateRoot}\{id}");

    private bool SessionIntact(string id) =>
        fs.File.Exists($@"{StateRoot}\{id}\events.jsonl") && fs.File.Exists($@"{StateRoot}\{id}\workspace.yaml");

    private (IFileSystem System, IDirectory Directory) FileSystemThatFailsToDelete(Exception failure)
    {
        var directory = Substitute.For<IDirectory>();
        directory.Exists(Arg.Any<string?>()).Returns(call => fs.Directory.Exists(call.Arg<string?>()));
        directory.When(d => d.Delete(Arg.Any<string>(), Arg.Any<bool>())).Throw(failure);
        var system = Substitute.For<IFileSystem>();
        system.Path.Returns(fs.Path);
        system.File.Returns(fs.File);
        system.FileInfo.Returns(fs.FileInfo);
        system.DirectoryInfo.Returns(fs.DirectoryInfo);
        system.Directory.Returns(directory);
        return (system, directory);
    }

    [Fact]
    public async Task Removes_the_runs_own_session_folder()
    {
        var id = AddSession();
        var sibling = AddSession();
        fs.AddFile($@"{Home}\session-store.db", new MockFileData("db"));

        var outcome = await Create().RemoveAsync(id, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken);

        outcome.ShouldBe(EvolveSessionCleanupOutcome.Removed);
        SessionExists(id).ShouldBeFalse();
        SessionIntact(sibling).ShouldBeTrue();
        fs.File.Exists($@"{Home}\session-store.db").ShouldBeTrue();
        var entry = logger.Entries.Single();
        entry.Level.ShouldBe(LogLevel.Information);
        entry.Properties["SessionId"].ShouldBe(id);
    }

    [Fact]
    public async Task Removes_a_folder_whose_workspace_has_no_id_key()
    {
        var id = AddSession(yaml: $"cwd: '{SkillAnalysisActivity.WorkingDirectory}'\n");

        var outcome = await Create().RemoveAsync(id, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken);

        outcome.ShouldBe(EvolveSessionCleanupOutcome.Removed);
        SessionExists(id).ShouldBeFalse();
    }

    [Fact]
    public async Task Keeps_folder_when_cwd_is_not_evolves()
    {
        var id = AddSession(cwd: @"C:\repo\real-project");

        var outcome = await Create().RemoveAsync(id, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken);

        outcome.ShouldBe(EvolveSessionCleanupOutcome.CwdMismatch);
        SessionIntact(id).ShouldBeTrue();
        logger.Entries.Single().Level.ShouldBe(LogLevel.Warning);
    }

    [Fact]
    public async Task Keeps_folder_when_workspace_has_no_cwd()
    {
        var id = NewId();
        AddSession(id, yaml: $"id: {id}\nname: x\n");

        var outcome = await Create().RemoveAsync(id, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken);

        outcome.ShouldBe(EvolveSessionCleanupOutcome.CwdMismatch);
        SessionIntact(id).ShouldBeTrue();
    }

    [Fact]
    public async Task Accepts_a_cwd_with_a_trailing_separator_and_different_case()
    {
        var trailing = AddSession(cwd: SkillAnalysisActivity.WorkingDirectory + @"\");
        var upper = AddSession(cwd: SkillAnalysisActivity.WorkingDirectory.ToUpperInvariant());

        (await Create().RemoveAsync(trailing, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken)).ShouldBe(EvolveSessionCleanupOutcome.Removed);
        (await Create().RemoveAsync(upper, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken)).ShouldBe(EvolveSessionCleanupOutcome.Removed);
    }

    [Fact]
    public async Task Rejects_the_same_leaf_under_another_parent()
    {
        var id = AddSession(cwd: @"C:\somewhere\else\ai-session-stats-evolve");

        var outcome = await Create().RemoveAsync(id, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken);

        outcome.ShouldBe(EvolveSessionCleanupOutcome.CwdMismatch);
        SessionIntact(id).ShouldBeTrue();
    }

    [Fact]
    public async Task Keeps_folder_without_workspace_yaml()
    {
        var id = AddSession(withWorkspace: false);

        var outcome = await Create().RemoveAsync(id, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken);

        outcome.ShouldBe(EvolveSessionCleanupOutcome.NoWorkspace);
        fs.File.Exists($@"{StateRoot}\{id}\events.jsonl").ShouldBeTrue();
    }

    [Theory]
    [InlineData("cwd: 'unterminated")]
    [InlineData("")]
    [InlineData("just a scalar")]
    [InlineData("- first\n- second\n")]
    public async Task Keeps_folder_with_unparseable_empty_or_non_mapping_yaml(string yaml)
    {
        var id = AddSession(yaml: yaml);

        var outcome = await Create().RemoveAsync(id, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken);

        outcome.ShouldBe(EvolveSessionCleanupOutcome.Unreadable);
        SessionIntact(id).ShouldBeTrue();
    }

    [Fact]
    public async Task Keeps_folder_when_it_existed_before_the_run()
    {
        var id = AddSession();

        var outcome = await Create().RemoveAsync(id, CleanupWorkingFolder.Evolve, true, TestContext.Current.CancellationToken);

        outcome.ShouldBe(EvolveSessionCleanupOutcome.ExistedBeforeRun);
        SessionIntact(id).ShouldBeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("*")]
    [InlineData(@"..\x")]
    [InlineData(@"..\..\Users")]
    [InlineData("{8f0c5a36-3b57-4e0a-9f7e-0a8a3f6a1b11}")]
    [InlineData("zzzzzzzz-zzzz-zzzz-zzzz-zzzzzzzzzzzz")]
    public async Task Rejects_invalid_ids(string id)
    {
        var sibling = AddSession();

        var outcome = await Create().RemoveAsync(id, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken);

        outcome.ShouldBe(EvolveSessionCleanupOutcome.InvalidId);
        Create().Exists(id).ShouldBeFalse();
        SessionIntact(sibling).ShouldBeTrue();
        fs.Directory.Exists(Home).ShouldBeTrue();
        fs.Directory.Exists(StateRoot).ShouldBeTrue();
    }

    [Fact]
    public async Task Keeps_reparse_point_folder()
    {
        var id = AddSession();
        var folder = $@"{StateRoot}\{id}";
        fs.File.SetAttributes(folder, FileAttributes.Directory | FileAttributes.ReparsePoint);

        var outcome = await Create().RemoveAsync(id, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken);

        outcome.ShouldBe(EvolveSessionCleanupOutcome.ReparsePoint);
    }

    [Fact]
    public async Task Keeps_folder_with_mismatching_id_key()
    {
        var id = AddSession(yaml: $"id: {NewId()}\ncwd: '{SkillAnalysisActivity.WorkingDirectory}'\n");

        var outcome = await Create().RemoveAsync(id, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken);

        outcome.ShouldBe(EvolveSessionCleanupOutcome.IdMismatch);
        SessionIntact(id).ShouldBeTrue();
    }

    [Fact]
    public async Task Refuses_a_root_that_is_not_fully_qualified()
    {
        options.Value.CopilotHome = @"relative\home";
        var id = NewId();
        var folder = $@"relative\home\session-state\{id}";
        fs.AddDirectory(folder);
        fs.AddFile($@"{folder}\workspace.yaml", new MockFileData($"id: {id}\ncwd: '{SkillAnalysisActivity.WorkingDirectory}'\n"));

        var outcome = await Create().RemoveAsync(id, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken);

        outcome.ShouldBe(EvolveSessionCleanupOutcome.OutsideRoot);
        Create().Exists(id).ShouldBeFalse();
        fs.File.Exists($@"{folder}\workspace.yaml").ShouldBeTrue();
    }

    [Fact]
    public async Task Reports_not_found_when_the_cli_did_not_create_the_folder()
    {
        var sibling = AddSession();

        var outcome = await Create().RemoveAsync(NewId(), CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken);

        outcome.ShouldBe(EvolveSessionCleanupOutcome.NotFound);
        SessionIntact(sibling).ShouldBeTrue();
        logger.Entries.Single().Level.ShouldBe(LogLevel.Warning);
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task Reports_failure_without_throwing_when_delete_fails(Type failureType)
    {
        var id = AddSession();
        var failure = (Exception)Activator.CreateInstance(failureType, @"denied for C:\Users\name\file")!;
        var (system, directory) = FileSystemThatFailsToDelete(failure);

        var outcome = await Create(system).RemoveAsync(id, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken);

        outcome.ShouldBe(EvolveSessionCleanupOutcome.Failed);
        directory.Received(1).Delete($@"{StateRoot}\{id}", true);
        var entry = logger.Entries.Single();
        entry.Level.ShouldBe(LogLevel.Warning);
        entry.Properties["ExceptionType"].ShouldBe(failureType.Name);
        entry.Message.ShouldNotContain(@"C:\");
        entry.Message.ShouldNotContain("name");
    }

    [Fact]
    public async Task Uses_the_child_copilot_home_not_CopilotRoot()
    {
        options.Value.CopilotRoot = CopilotRoot;
        var id = AddSession();
        AddSession(id, stateRoot: CopilotRoot);

        var outcome = await Create().RemoveAsync(id, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken);

        outcome.ShouldBe(EvolveSessionCleanupOutcome.Removed);
        SessionExists(id).ShouldBeFalse();
        fs.File.Exists($@"{CopilotRoot}\{id}\workspace.yaml").ShouldBeTrue();
    }

    [Fact]
    public async Task Never_logs_paths_or_workspace_values()
    {
        var removed = AddSession();
        var mismatch = AddSession(cwd: @"C:\repo\real-project");
        var unreadable = AddSession(yaml: "cwd: 'unterminated");
        var failing = AddSession();
        var (system, _) = FileSystemThatFailsToDelete(new IOException(@"C:\Users\name\secret"));
        var cleanup = Create();

        await cleanup.RemoveAsync(removed, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken);
        await cleanup.RemoveAsync(mismatch, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken);
        await cleanup.RemoveAsync(unreadable, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken);
        await cleanup.RemoveAsync(NewId(), CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken);
        await cleanup.RemoveAsync(@"..\..\Users\name", CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken);
        await Create(system).RemoveAsync(failing, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken);

        var text = logger.AllText().ToArray();
        text.ShouldNotBeEmpty();
        text.ShouldAllBe(item => !item.Contains(@"C:\") && !item.Contains("copilot-home") && !item.Contains(DigestText) && !item.Contains("name"));
    }

    [Fact]
    public void Exists_is_true_for_a_folder_or_a_file_with_the_id()
    {
        var folder = AddSession();
        var file = NewId();
        fs.AddFile($@"{StateRoot}\{file}", new MockFileData("x"));

        Create().Exists(folder).ShouldBeTrue();
        Create().Exists(file).ShouldBeTrue();
        Create().Exists(NewId()).ShouldBeFalse();
    }

    [Fact]
    public void Exists_rejects_a_non_guid_id_even_when_a_folder_with_that_name_exists()
    {
        fs.AddDirectory($@"{StateRoot}\not-a-guid");

        Create().Exists("not-a-guid").ShouldBeFalse();
    }

    [Fact]
    public void Folder_choices_resolve_to_distinct_constant_folders()
    {
        Enum.GetNames<CleanupWorkingFolder>().ShouldBe(["Evolve", "Report"]);
        ReportActivityTracker.WorkingDirectory.ShouldBe(Path.Combine(Path.GetTempPath(), "ai-session-stats-report"));
        ReportActivityTracker.WorkingDirectory.ShouldNotBe(SkillAnalysisActivity.WorkingDirectory);
    }

    [Fact]
    public async Task Report_choice_removes_a_session_in_the_report_folder()
    {
        var id = AddSession(cwd: ReportActivityTracker.WorkingDirectory);

        var outcome = await Create().RemoveAsync(id, CleanupWorkingFolder.Report, false, TestContext.Current.CancellationToken);

        outcome.ShouldBe(EvolveSessionCleanupOutcome.Removed);
        SessionExists(id).ShouldBeFalse();
    }

    [Fact]
    public async Task Report_choice_refuses_a_session_in_evolves_folder()
    {
        var id = AddSession(cwd: SkillAnalysisActivity.WorkingDirectory);

        var outcome = await Create().RemoveAsync(id, CleanupWorkingFolder.Report, false, TestContext.Current.CancellationToken);

        outcome.ShouldBe(EvolveSessionCleanupOutcome.CwdMismatch);
        SessionIntact(id).ShouldBeTrue();
    }

    [Fact]
    public async Task Evolve_choice_refuses_a_session_in_the_report_folder()
    {
        var id = AddSession(cwd: ReportActivityTracker.WorkingDirectory);

        var outcome = await Create().RemoveAsync(id, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken);

        outcome.ShouldBe(EvolveSessionCleanupOutcome.CwdMismatch);
        SessionIntact(id).ShouldBeTrue();
    }

    [Fact]
    public async Task Report_choice_refuses_the_users_own_working_folder()
    {
        var id = AddSession(cwd: @"C:\work\other-project");

        var outcome = await Create().RemoveAsync(id, CleanupWorkingFolder.Report, false, TestContext.Current.CancellationToken);

        outcome.ShouldBe(EvolveSessionCleanupOutcome.CwdMismatch);
        SessionIntact(id).ShouldBeTrue();
    }

    [Fact]
    public void Cleanup_has_no_overload_that_takes_a_working_folder_path()
    {
        foreach (var type in new[] { typeof(IEvolveSessionCleanup), typeof(CopilotEvolveSessionCleanup) })
        {
            var methods = type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(method => method.Name.Contains("Remove", StringComparison.Ordinal) || method.Name.Contains("Exists", StringComparison.Ordinal));

            foreach (var method in methods)
            {
                var strings = method.GetParameters().Count(parameter => parameter.ParameterType == typeof(string));
                strings.ShouldBe(1, $"{type.Name}.{method.Name} may take the session id as its only string");
            }
        }

        var remove = typeof(IEvolveSessionCleanup).GetMethod(nameof(IEvolveSessionCleanup.RemoveAsync));
        remove.ShouldNotBeNull();
        remove.GetParameters().Select(parameter => parameter.ParameterType)
            .ShouldBe([typeof(string), typeof(CleanupWorkingFolder), typeof(bool), typeof(CancellationToken)]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(-1)]
    public async Task An_undefined_working_folder_value_fails_and_deletes_nothing(int value)
    {
        // Sessions in both known folders: no fallback to either may delete them.
        var evolve = AddSession(cwd: SkillAnalysisActivity.WorkingDirectory);
        var report = AddSession(cwd: ReportActivityTracker.WorkingDirectory);

        var evolveOutcome = await Create().RemoveAsync(evolve, (CleanupWorkingFolder)value, false, TestContext.Current.CancellationToken);
        var reportOutcome = await Create().RemoveAsync(report, (CleanupWorkingFolder)value, false, TestContext.Current.CancellationToken);

        evolveOutcome.ShouldBe(EvolveSessionCleanupOutcome.Failed);
        reportOutcome.ShouldBe(EvolveSessionCleanupOutcome.Failed);
        SessionIntact(evolve).ShouldBeTrue();
        SessionIntact(report).ShouldBeTrue();
    }

    private IFileSystem FileSystemThatKeeps(params string[] lockedFiles)
    {
        var file = Substitute.For<IFile>();
        file.Exists(Arg.Any<string?>()).Returns(call => fs.File.Exists(call.Arg<string?>()));
        file.GetAttributes(Arg.Any<string>()).Returns(call => fs.File.GetAttributes(call.Arg<string>()));
        file.ReadAllTextAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call => fs.File.ReadAllTextAsync(call.Arg<string>()));
        file.When(f => f.Delete(Arg.Any<string>())).Do(call =>
        {
            var path = call.Arg<string>();
            deletions.Add(fs.Path.GetFileName(path));
            if (lockedFiles.Contains(fs.Path.GetFileName(path)))
            {
                throw new IOException("in use");
            }

            fs.File.Delete(path);
        });
        var system = Substitute.For<IFileSystem>();
        system.Path.Returns(fs.Path);
        system.File.Returns(file);
        system.Directory.Returns(fs.Directory);
        return system;
    }

    private readonly System.Collections.Generic.List<string> deletions = [];

    [Fact]
    public async Task Deletes_the_prompts_after_the_other_files_and_the_workspace_last()
    {
        var id = AddSession();
        fs.AddFile($@"{StateRoot}\{id}\zz.log", new MockFileData("x"));
        fs.AddFile($@"{StateRoot}\{id}\files\deep\note.txt", new MockFileData("x"));

        var outcome = await Create(FileSystemThatKeeps()).RemoveAsync(id, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken);

        outcome.ShouldBe(EvolveSessionCleanupOutcome.Removed);
        SessionExists(id).ShouldBeFalse();
        deletions.Count.ShouldBe(4);
        deletions.TakeLast(2).ShouldBe(["events.jsonl", "workspace.yaml"]);
    }

    [Fact]
    public async Task A_file_in_use_keeps_only_itself_and_the_workspace()
    {
        var id = AddSession();
        fs.AddFile($@"{StateRoot}\{id}\files\locked.txt", new MockFileData("x"));
        fs.AddFile($@"{StateRoot}\{id}\files\other.txt", new MockFileData("x"));

        var outcome = await Create(FileSystemThatKeeps("locked.txt")).RemoveAsync(id, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken);

        outcome.ShouldBe(EvolveSessionCleanupOutcome.Failed);
        fs.Directory.GetFiles($@"{StateRoot}\{id}", "*", SearchOption.AllDirectories).Select(path => fs.Path.GetFileName(path))
            .ShouldBe(["locked.txt", "workspace.yaml"], ignoreOrder: true);
    }

    [Fact]
    public async Task The_workspace_stays_when_the_prompts_cannot_be_deleted()
    {
        var id = AddSession();

        var outcome = await Create(FileSystemThatKeeps("events.jsonl")).RemoveAsync(id, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken);

        outcome.ShouldBe(EvolveSessionCleanupOutcome.Failed);
        SessionIntact(id).ShouldBeTrue();
    }

    [Fact]
    public async Task A_file_that_appears_while_the_folder_is_deleted_stays_and_so_does_the_workspace()
    {
        var id = AddSession();
        var folder = $@"{StateRoot}\{id}";
        var late = $@"{folder}\late.txt";
        var listings = 0;
        var directory = Substitute.For<IDirectory>();
        directory.Exists(Arg.Any<string?>()).Returns(call => fs.Directory.Exists(call.Arg<string?>()));
        directory.EnumerateFileSystemEntries(folder).Returns(_ =>
        {
            if (++listings == 2)
            {
                fs.AddFile(late, new MockFileData("x"));
            }

            return fs.Directory.EnumerateFileSystemEntries(folder);
        });
        directory.When(d => d.Delete(Arg.Any<string>(), Arg.Any<bool>())).Do(call => fs.Directory.Delete(call.Arg<string>(), call.Arg<bool>()));
        var system = FileSystemThatKeeps();
        system.Directory.Returns(directory);

        var outcome = await Create(system).RemoveAsync(id, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken);

        outcome.ShouldBe(EvolveSessionCleanupOutcome.Failed);
        fs.File.Exists($@"{folder}\workspace.yaml").ShouldBeTrue();
        fs.File.Exists(late).ShouldBeTrue();
    }

    [Fact]
    public async Task On_a_real_disk_an_open_file_and_a_link_leave_only_the_open_file_and_the_workspace()
    {
        var home = Directory.CreateTempSubdirectory("si-cleanup-");
        var target = Directory.CreateTempSubdirectory("si-cleanup-target-");
        try
        {
            var id = NewId();
            var folder = Directory.CreateDirectory(Path.Combine(home.FullName, "session-state", id)).FullName;
            await File.WriteAllTextAsync(Path.Combine(folder, "workspace.yaml"), $"id: {id}\ncwd: '{SkillAnalysisActivity.WorkingDirectory}'\n", TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(folder, "events.jsonl"), DigestText, TestContext.Current.CancellationToken);
            var kept = Path.Combine(target.FullName, "kept.txt");
            await File.WriteAllTextAsync(kept, "x", TestContext.Current.CancellationToken);
            await LinkFolderAsync(Path.Combine(folder, "link"), target.FullName);
            var cleanup = new CopilotEvolveSessionCleanup(new FileSystem(), Options(home.FullName), logger);
            var open = Path.Combine(folder, "open.log");

            if (OperatingSystem.IsWindows())
            {
                // Only Windows refuses to delete an open file.
                await using (new FileStream(open, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    (await cleanup.RemoveAsync(id, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken)).ShouldBe(EvolveSessionCleanupOutcome.Failed);
                    Directory.GetFileSystemEntries(folder).Select(path => Path.GetFileName(path)).ShouldBe(["open.log", "workspace.yaml"], ignoreOrder: true);
                }
            }

            (await cleanup.RemoveAsync(id, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken)).ShouldBe(EvolveSessionCleanupOutcome.Removed);
            Directory.Exists(folder).ShouldBeFalse();
            File.Exists(kept).ShouldBeTrue();
        }
        finally
        {
            home.Delete(recursive: true);
            target.Delete(recursive: true);
        }

        static IOptions<SessionInsightsOptions> Options(string home)
        {
            var options = TestSupport.Options();
            options.Value.CopilotHome = home;
            return options;
        }
    }

    // A junction on Windows, because a symbolic link needs a right that a normal account does not have.
    private static async Task LinkFolderAsync(string link, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }

        var result = await new ProcessRunner().RunAsync(
            new ProcessSpec("cmd.exe", ["/d", "/c", "mklink", "/J", link, target], Path.GetTempPath()), TestContext.Current.CancellationToken);
        result.ExitCode.ShouldBe(0);
    }

    // What a folder without access or on a lost drive looks like: Directory.Exists says no, and reading its attributes says why.
    private IFileSystem FileSystemThatCannotLook(Func<Exception?> failure)
    {
        var directory = Substitute.For<IDirectory>();
        directory.Exists(Arg.Any<string?>()).Returns(call => failure() is null && fs.Directory.Exists(call.Arg<string?>()));
        directory.EnumerateFileSystemEntries(Arg.Any<string>()).Returns(call => fs.Directory.EnumerateFileSystemEntries(call.Arg<string>()));
        directory.When(d => d.Delete(Arg.Any<string>(), Arg.Any<bool>())).Do(call => fs.Directory.Delete(call.ArgAt<string>(0), call.ArgAt<bool>(1)));
        var file = Substitute.For<IFile>();
        file.GetAttributes(Arg.Any<string>()).Returns(call => failure() is { } thrown ? throw thrown : fs.File.GetAttributes(call.Arg<string>()));
        file.Exists(Arg.Any<string?>()).Returns(call => failure() is null && fs.File.Exists(call.Arg<string?>()));
        file.ReadAllTextAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call => fs.File.ReadAllTextAsync(call.Arg<string>(), call.Arg<CancellationToken>()));
        file.When(f => f.Delete(Arg.Any<string>())).Do(call => fs.File.Delete(call.Arg<string>()));
        var system = Substitute.For<IFileSystem>();
        system.Path.Returns(fs.Path);
        system.File.Returns(file);
        system.Directory.Returns(directory);
        return system;
    }

    [Theory]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(IOException))]
    public async Task After_a_kill_a_folder_that_cannot_be_looked_at_is_not_gone(Type failureType)
    {
        var failure = (Exception)Activator.CreateInstance(failureType)!;
        var cleanup = Create(FileSystemThatCannotLook(() => failure));

        (await cleanup.RemoveAfterKillAsync(NewId(), CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken)).ShouldBeFalse();
    }

    [Fact]
    public async Task After_a_kill_a_session_on_a_drive_that_is_gone_is_not_gone()
    {
        options.Value.CopilotHome = @"Q:\copilot-home";

        (await Create().RemoveAfterKillAsync(NewId(), CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken)).ShouldBeFalse();
    }

    [Fact]
    public async Task After_a_kill_a_session_that_cannot_be_looked_at_the_second_time_is_not_gone()
    {
        var id = AddSession();
        Exception? failure = null;
        var cleanup = new CopilotEvolveSessionCleanup(FileSystemThatCannotLook(() => failure), options, logger)
        {
            Wait = (_, _) =>
            {
                failure = new UnauthorizedAccessException();
                return Task.CompletedTask;
            },
        };

        (await cleanup.RemoveAfterKillAsync(id, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken)).ShouldBeFalse();
        SessionExists(id).ShouldBeFalse();
    }

    [Fact]
    public async Task After_a_kill_a_session_is_gone_when_the_folder_of_all_sessions_is_not_there()
    {
        fs.AddDirectory(Home);

        (await Create().RemoveAfterKillAsync(NewId(), CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken)).ShouldBeTrue();
    }

    [Fact]
    public async Task After_a_kill_a_removed_session_or_none_at_all_counts_as_gone()
    {
        var id = AddSession();
        var cleanup = AfterKill(TimeSpan.Zero);

        (await cleanup.RemoveAfterKillAsync(id, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken)).ShouldBeTrue();
        SessionExists(id).ShouldBeFalse();
        (await cleanup.RemoveAfterKillAsync(NewId(), CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken)).ShouldBeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task After_a_kill_a_folder_that_comes_back_is_tried_once_more(bool removable)
    {
        var id = AddSession();
        var cleanupWithLateWrite = new CopilotEvolveSessionCleanup(fs, options, logger)
        {
            Wait = (delay, _) =>
            {
                delay.ShouldBe(TimeSpan.FromSeconds(2));
                SessionExists(id).ShouldBeFalse();

                // Written late: a folder without a workspace.yaml cannot be shown to be the app's own, so it stays.
                AddSession(id, withWorkspace: removable);
                return Task.CompletedTask;
            },
        };

        (await cleanupWithLateWrite.RemoveAfterKillAsync(id, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken)).ShouldBe(removable);
        SessionExists(id).ShouldBe(!removable);
    }

    [Fact]
    public async Task After_a_kill_a_session_that_does_not_pass_the_checks_stays_and_is_not_gone()
    {
        var id = AddSession(cwd: @"C:\repo\real-project");

        (await AfterKill(TimeSpan.Zero).RemoveAfterKillAsync(id, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken)).ShouldBeFalse();

        SessionIntact(id).ShouldBeTrue();
    }

    private CopilotEvolveSessionCleanup AfterKill(TimeSpan delay) => new(fs, options, logger) { SecondLookDelay = delay };

    [Fact]
    public async Task An_entry_that_is_not_listed_by_its_full_path_stays_and_so_does_the_workspace()
    {
        var id = AddSession();
        var note = $@"{StateRoot}\{id}\note.txt";
        fs.AddFile(note, new MockFileData("x"));
        var directory = Substitute.For<IDirectory>();
        directory.Exists(Arg.Any<string?>()).Returns(call => fs.Directory.Exists(call.Arg<string?>()));
        directory.EnumerateFileSystemEntries($@"{StateRoot}\{id}").Returns([$@"{StateRoot}\{id}\files\..\note.txt", $@"{StateRoot}\{id}\workspace.yaml"]);
        var system = FileSystemThatKeeps();
        system.Directory.Returns(directory);

        var outcome = await Create(system).RemoveAsync(id, CleanupWorkingFolder.Evolve, false, TestContext.Current.CancellationToken);

        outcome.ShouldBe(EvolveSessionCleanupOutcome.Failed);
        deletions.ShouldBe(["events.jsonl"]);
        fs.File.Exists(note).ShouldBeTrue();
        fs.File.Exists($@"{StateRoot}\{id}\workspace.yaml").ShouldBeTrue();
    }
}
