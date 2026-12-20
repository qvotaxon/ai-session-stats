using System;
using System.IO;
using System.IO.Abstractions;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>On a real disk, Windows only.</summary>
[SupportedOSPlatform("windows")]
public sealed class ConsentDiskTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "si-consent-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private ConsentFixture Fixture()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows ACLs only.");
        return new ConsentFixture(new FileSystem(), root, new UserOnlyFileAccess(), new UserOnlyFolderAccess());
    }

    private static void ShouldBeUserOnly(string path)
    {
        var rules = new FileInfo(path).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier));
        rules.Count.ShouldBe(1);
        ((FileSystemAccessRule)rules[0]!).IdentityReference.ShouldBe(WindowsIdentity.GetCurrent().User!);
    }

    [Fact]
    public async Task ConsentsJson_AfterSecondWrite_StillUserOnly()
    {
        var f = Fixture();
        await f.Service.DeclineAsync(ConsentKinds.UsageHistory, CancellationToken.None);
        ShouldBeUserOnly(f.ConsentsPath);
        await f.Service.GiveAsync(ConsentKinds.UsageHistory, CancellationToken.None);
        ShouldBeUserOnly(f.ConsentsPath);
        new FileInfo(f.ConsentsPath).GetAccessControl().AreAccessRulesProtected.ShouldBeTrue();
    }

    [Fact]
    public async Task Startup_HistoryWithdrawn_FolderLockMarkersAndAsideFilesRemoved()
    {
        var f = Fixture();
        await f.Service.GiveAsync(ConsentKinds.UsageHistory, CancellationToken.None);
        File.WriteAllText(Path.Combine(root, "snapshots.clear-pending"), "x");
        File.WriteAllText(Path.Combine(root, "consents.unreadable-20261201T100000Z.json"), "x");
        await f.Service.WithdrawAsync(ConsentKinds.UsageHistory, CancellationToken.None);
        await f.Service.StartAsync(CancellationToken.None);
        Directory.GetFileSystemEntries(root).ShouldBe([Path.Combine(root, "consents.json")]);
    }
}
