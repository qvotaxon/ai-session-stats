using System;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Snapshots;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Snapshots.StoreFixture;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>On a real disk, Windows only: the user-only access rule, the lock file and deleting while the store holds it.</summary>
[SupportedOSPlatform("windows")]
public sealed class SnapshotStoreDiskTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "si-snapshots-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class ProbingAccess(string lockPath) : ISnapshotFolderAccess
    {
        public bool Called { get; private set; }

        public bool OpenedByOthers { get; private set; }

        public bool TryRestrictToCurrentUser(string folder)
        {
            Called = true;
            try
            {
                using var other = new FileStream(lockPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                OpenedByOthers = true;
            }
            catch (IOException)
            {
                // The store holds the lock, as it should.
            }

            return true;
        }
    }

    private StoreFixture Fixture(ISnapshotFolderAccess? access = null)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows ACLs and file sharing only.");
        return new StoreFixture(new FileSystem(), root, access ?? new UserOnlyFolderAccess());
    }

    [Fact]
    public async Task MonthFile_AfterRewrite_StillUserOnly()
    {
        var fx = Fixture();
        await fx.GrantAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 10));
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 20));

        var me = WindowsIdentity.GetCurrent().User!;
        foreach (var path in new[] { fx.MonthPath("2026-12"), Path.Combine(fx.Folder, "index.json"), fx.SaltPath })
        {
            var rules = new FileInfo(path).GetAccessControl().GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier));
            rules.Count.ShouldBeGreaterThan(0);
            rules.Cast<FileSystemAccessRule>().ShouldAllBe(rule => rule.IdentityReference.Equals(me));
        }

        new DirectoryInfo(fx.Folder).GetAccessControl().AreAccessRulesProtected.ShouldBeTrue();
    }

    [Fact]
    public async Task Clear_WhileLockHeldByStore_OnlySaltAndClearedJsonRemain()
    {
        var fx = Fixture();
        await fx.GrantAsync();
        fx.Gate.Given.Add(ConsentKinds.AgentNames);
        var slice = fx.Slice("a", Day(12, 20));
        await fx.UpsertAsync([slice], [new NameRecord(slice.ContributionId, NameKinds.Skill, "review", 1)]);

        (await fx.Store.ClearAsync(StoreFixture.Built, CancellationToken.None)).ShouldBe(SnapshotStoreResult.Written);

        fx.FilesUnderFolder().ShouldBe(["cleared.json", "salt.json"]);
        Directory.Exists(fx.NamesFolder).ShouldBeFalse();
    }

    [Fact]
    public async Task DeleteHistory_WhileLockHeldByStore_FolderAndLockRemoved()
    {
        var fx = Fixture();
        await fx.GrantAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));
        File.Exists(fx.LockPath).ShouldBeTrue();
        File.WriteAllText(fx.MarkerPath, "marker");

        await fx.Store.DeleteHistoryAsync(CancellationToken.None);

        Directory.Exists(fx.Folder).ShouldBeFalse();
        File.Exists(fx.LockPath).ShouldBeFalse();
        File.Exists(fx.MarkerPath).ShouldBeFalse();
    }

    [Fact]
    public async Task Lock_HeldByAnotherProcess_BlocksTheStoreUntilReleased()
    {
        var fx = Fixture();
        await fx.GrantAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));
        using var other = new FileStream(fx.LockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var blocked = fx.UpsertAsync(fx.Slice("b", Day(12, 21)));

        // Wait until the store has found the lock taken and is retrying, then release it: no fixed delay decides the outcome.
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!fx.Logger.Entries.Any(e => e.Template.Contains("held elsewhere", StringComparison.Ordinal)))
        {
            DateTime.UtcNow.ShouldBeLessThan(deadline);
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        blocked.IsCompleted.ShouldBeFalse();
        other.Dispose();
        (await blocked.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken)).ShouldBe(SnapshotStoreResult.Written);
    }

    [Fact]
    public async Task Lock_WhileHeldByStore_NoOtherHandleCanOpenIt()
    {
        var probe = new ProbingAccess(Path.Combine(root, "snapshots.lock"));
        var fx = Fixture(probe);

        // EnsureFolder runs inside the lock, so the probe sees the lock as other processes do.
        await fx.GrantAsync();

        probe.Called.ShouldBeTrue();
        probe.OpenedByOthers.ShouldBeFalse();
    }

    [Fact]
    public async Task Acl_CannotBeSet_NothingWrittenAndStateReported()
    {
        var access = new FakeAccess { Succeeds = false };
        var fx = Fixture(access);

        (await fx.Store.CreateSaltForGrantAsync(new GrantFacts(false, false, false), CancellationToken.None)).ShouldBe(GrantSaltResult.FolderNotRestricted);

        Directory.Exists(fx.Folder).ShouldBeFalse();

        // A folder that exists but whose access rule cannot be set (again) is not written to either.
        access.Succeeds = true;
        await fx.GrantAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));
        access.Succeeds = false;
        fx.NewStore();

        (await fx.UpsertAsync(fx.Slice("b", Day(12, 21)))).ShouldBe(SnapshotStoreResult.FolderNotRestricted);
        fx.Stored("2026-12").Count.ShouldBe(1);
    }
}
