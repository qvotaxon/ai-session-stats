using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>
/// Links and sharing rules on a real disk, Windows only (issue #695): the mock file system does not model junctions. Everything happens in
/// a new temporary folder.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class UsageHistoryOwnFilesDiskTests : IDisposable
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly string temp = Directory.CreateTempSubdirectory("si-own-files-").FullName;
    private readonly List<string> junctions = [];

    private string Root => Path.Combine(temp, "data");

    private string Folder => Path.Combine(Root, "snapshots");

    public void Dispose()
    {
        foreach (var link in junctions.Where(Directory.Exists))
        {
            Directory.Delete(link);
        }

        Directory.Delete(temp, recursive: true);
    }

    [Theory]
    [InlineData("snapshots", "usage-history")]
    [InlineData("names", "usage-history")]
    [InlineData("names", "agent-names")]
    public async Task Withdrawal_ThroughALink_OwnFilesGoAndAForeignFileAndTheLinkStay(string linked, string kind)
    {
        RequireWindows();
        var (fixture, link, target) = await LinkedAsync(linked);
        File.WriteAllText(Path.Combine(target, "notes.txt"), "mine");

        (await fixture.Service.WithdrawAsync(kind, Ct)).ShouldBeDoneResult();

        Directory.Exists(link).ShouldBeTrue();
        new DirectoryInfo(link).Attributes.HasFlag(FileAttributes.ReparsePoint).ShouldBeTrue();
        Directory.GetFileSystemEntries(target).Select(Path.GetFileName).ShouldBe(["notes.txt"]);
    }

    [Theory]
    [InlineData("snapshots", "usage-history")]
    [InlineData("names", "usage-history")]
    [InlineData("names", "agent-names")]
    public async Task Withdrawal_ThroughALinkWithNothingElse_LinkGoesAndTheTargetStays(string linked, string kind)
    {
        RequireWindows();
        var (fixture, link, target) = await LinkedAsync(linked);

        (await fixture.Service.WithdrawAsync(kind, Ct)).ShouldBeDoneResult();

        Directory.Exists(link).ShouldBeFalse();
        Directory.Exists(target).ShouldBeTrue();
        Directory.GetFileSystemEntries(target).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("snapshots", "usage-history")]
    [InlineData("names", "usage-history")]
    [InlineData("names", "agent-names")]
    [InlineData("snapshots", "agent-names")]
    public async Task Withdrawal_LinkTargetGone_FailsAndTheAnswerStaysRecorded(string linked, string kind)
    {
        RequireWindows();
        var (fixture, link, target) = await LinkedAsync(linked);
        Directory.Delete(target, recursive: true);

        await Should.ThrowAsync<IOException>(() => fixture.Service.WithdrawAsync(kind, Ct));

        fixture.ReadConsents().ShouldContain("withdraw");
        new DirectoryInfo(link).Attributes.HasFlag(FileAttributes.ReparsePoint).ShouldBeTrue();
        if (kind == "usage-history")
        {
            fixture.Reader.HasStartupWork().ShouldBeTrue("the next start repeats it");
        }
        else
        {
            // A give does not record itself over names that may still be there: it finishes the withdrawal first, and that fails too.
            await Should.ThrowAsync<IOException>(() => fixture.Service.GiveAsync(kind, Ct));
        }
    }

    [Theory]
    [InlineData(FileShare.None)]
    [InlineData(FileShare.Read)]
    public async Task Withdrawal_OwnFileHeldOpen_FailsAndTheFileIsNotTakenForForeign(FileShare share)
    {
        RequireWindows();
        var fixture = await GivenAsync();
        var held = Path.Combine(Folder, "index.json");
        File.WriteAllText(held, "{\"other\":1}");
        if (share == FileShare.Read)
        {
            File.WriteAllText(held, "{\"entries\":{},\"sessions\":{}}");
        }

        using (new FileStream(held, FileMode.Open, FileAccess.Read, share))
        {
            await Should.ThrowAsync<IOException>(() => fixture.Service.WithdrawAsync("usage-history", Ct));
        }

        File.Exists(held).ShouldBeTrue();
    }

    [Theory]
    [InlineData(FileOptions.None)]
    [InlineData(FileOptions.DeleteOnClose)]
    public void IsOwnFile_TheirFileHeldOpenForWritingOrDeleting_IsStillReadAndSeenAsTheirs(FileOptions holder)
    {
        RequireWindows();
        var path = Path.Combine(temp, "index.json");
        File.WriteAllText(path, "{\"other\":1}");

        // Another program with write access, and with delete access for DeleteOnClose, that shares everything.
        using var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete, 1, holder);

        SnapshotFiles.IsOwnFile(new FileSystem(), path, OwnSnapshotFiles.Place.Root, checkContent: true).ShouldBeFalse();
    }

    private static void RequireWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Junctions and sharing modes are those of Windows.");
        }
    }

    private async Task<ConsentFixture> GivenAsync()
    {
        var fixture = new ConsentFixture(new FileSystem(), Root);
        await fixture.GiveBothAsync();
        return fixture;
    }

    /// <summary>Both kinds given and some files of ours, with <c>snapshots/</c> or <c>names/</c> moved behind a junction.</summary>
    private async Task<(ConsentFixture Fixture, string Link, string Target)> LinkedAsync(string linked)
    {
        var fixture = await GivenAsync();
        var link = linked == "snapshots" ? Folder : Path.Combine(Folder, "names");
        var target = Path.Combine(temp, "target");
        if (Directory.Exists(link))
        {
            Directory.Move(link, target);
        }
        else
        {
            Directory.CreateDirectory(target);
        }

        MakeJunction(link, target);
        fixture.WriteFolder("names/2026-12.jsonl", "{\"contributionId\":\"a\"}");
        if (linked == "snapshots")
        {
            fixture.WriteFolder("2026-12.jsonl", "{\"contributionId\":\"a\"}");
        }
        else
        {
            // Only names/ is behind the link; an agent-names withdrawal leaves the rest of snapshots/.
            fixture.WriteFolder("2026-11.jsonl", "{\"contributionId\":\"a\"}");
        }

        return (fixture, link, target);
    }

    private void MakeJunction(string link, string target)
    {
        junctions.Add(link);
        var start = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        process.ExitCode.ShouldBe(0, "the junction could not be made");
    }
}
