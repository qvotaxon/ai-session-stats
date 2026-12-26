using System;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>The key file of the folder confirmation hash (issue #657): its own file in the data root, user-only, never part of the salt or the consent record.</summary>
public sealed class FolderConfirmationKeyTests
{
    private static FolderConfirmationKey KeyOf(ConsentFixture f) =>
        new(f.Fs, Options.Create(new SessionInsightsOptions { DataRoot = f.Root }), f.FileAccess);

    private static string KeyPath(ConsentFixture f) => f.Fs.Path.Combine(f.Root, "folder-confirmation.key");

    [Fact]
    public void Key_Missing_ReadsMissing() =>
        KeyOf(new ConsentFixture()).Read(out var key).ShouldBe(FolderConfirmationKeyState.Missing);

    [Fact]
    public void Key_Ensure_Creates32RandomBytesThroughAUserOnlyTemp()
    {
        var f = new ConsentFixture();
        string? restricted = null;
        f.Files.OnRestrict = file => restricted = file;

        var key = KeyOf(f).Ensure();

        key.ShouldNotBeNull();
        key.Length.ShouldBe(32);
        restricted.ShouldNotBeNull();
        restricted.ShouldNotBe(KeyPath(f));
        f.Fs.File.Exists(restricted).ShouldBeFalse();
        var stored = JsonNode.Parse(f.Fs.File.ReadAllText(KeyPath(f)))!;
        ((int)stored["schemaVersion"]!).ShouldBe(1);
        Convert.FromBase64String((string)stored["key"]!).ShouldBe(key);
        KeyOf(new ConsentFixture()).Ensure().ShouldNotBe(key);
    }

    [Fact]
    public void Key_EnsureAclFails_WritesNothingAndReturnsNull()
    {
        var f = new ConsentFixture();
        f.Files.Succeeds = false;

        KeyOf(f).Ensure().ShouldBeNull();

        f.AllFiles().ShouldBeEmpty();
    }

    [Fact]
    public void Key_Existing_EnsureKeepsIt()
    {
        var f = new ConsentFixture();
        var first = KeyOf(f).Ensure();

        KeyOf(f).Ensure().ShouldBe(first);
        KeyOf(f).Read(out var read).ShouldBe(FolderConfirmationKeyState.Ok);
        read.ShouldBe(first);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"schemaVersion\":2,\"key\":\"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=\"}")]
    [InlineData("{\"schemaVersion\":1,\"key\":\"not base64!\"}")]
    [InlineData("{\"schemaVersion\":1,\"key\":\"AAAA\"}")]
    [InlineData("{\"schemaVersion\":1,\"key\":5}")]
    public void Key_Unreadable_ReadsUnreadableAndEnsureReplacesIt(string content)
    {
        var f = new ConsentFixture();
        f.WriteRoot("folder-confirmation.key", content);

        KeyOf(f).Read(out _).ShouldBe(FolderConfirmationKeyState.Unreadable);
        var replaced = KeyOf(f).Ensure();

        replaced.ShouldNotBeNull();
        KeyOf(f).Read(out var read).ShouldBe(FolderConfirmationKeyState.Ok);
        read.ShouldBe(replaced);
    }

    [Fact]
    public void Key_File_DoesNotMakeDataHeld()
    {
        var f = new ConsentFixture();
        KeyOf(f).Ensure();

        f.Reader.DataHeld().ShouldBeFalse();
    }

    [Fact]
    public void Key_File_IsNotAnAsideFile()
    {
        var f = new ConsentFixture();
        KeyOf(f).Ensure();

        f.Store.AsideFiles().ShouldBeEmpty();
    }

    [Fact]
    public async Task Key_File_IsGoneAfterAWithdrawal()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        KeyOf(f).Ensure();

        await f.Service.WithdrawAsync(ConsentKinds.UsageHistory, CancellationToken.None);

        f.Fs.File.Exists(KeyPath(f)).ShouldBeFalse();
    }

    [Fact]
    public async Task Key_File_SurvivesClear()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        var key = KeyOf(f).Ensure();

        await f.NewClear().ClearAsync(CancellationToken.None);
        f.Fs.File.Exists(KeyPath(f)).ShouldBeTrue();
        KeyOf(f).Read(out var read).ShouldBe(FolderConfirmationKeyState.Ok);
        read.ShouldBe(key);
    }

    [Fact]
    public void Key_ToString_HoldsNoKey()
    {
        var f = new ConsentFixture();
        var key = KeyOf(f).Ensure()!;

        KeyOf(f).ToString().ShouldNotContain(Convert.ToBase64String(key));
    }
}

/// <summary>The key file on a real disk, Windows only.</summary>
[SupportedOSPlatform("windows")]
public sealed class FolderConfirmationKeyDiskTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "si-keyfile-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Key_RealDisk_OnlyTheUserHasAccess()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows ACLs only.");
        var key = new FolderConfirmationKey(new FileSystem(), Options.Create(new SessionInsightsOptions { DataRoot = root }), new UserOnlyFileAccess());

        key.Ensure().ShouldNotBeNull();

        var path = Path.Combine(root, "folder-confirmation.key");
        var security = new FileInfo(path).GetAccessControl();
        var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier));
        rules.Count.ShouldBe(1);
        ((FileSystemAccessRule)rules[0]!).IdentityReference.ShouldBe(WindowsIdentity.GetCurrent().User!);
        security.AreAccessRulesProtected.ShouldBeTrue();
        Directory.GetFiles(root).Select(Path.GetFileName).ShouldBe(["folder-confirmation.key"]);
    }
}
