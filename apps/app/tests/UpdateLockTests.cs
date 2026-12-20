using System;
using System.IO;
using Shouldly;
using Xunit;

namespace SessionInsights.App.Tests;

// The lock the updater holds (scripts/update-release.ps1 opens <data root>\update.lock with no sharing and deletes it on
// close): the exe reads it without ever taking it.
public sealed class UpdateLockTests : IDisposable
{
    private readonly string dataRoot = Path.Combine(Path.GetTempPath(), "si-lock-" + Guid.NewGuid().ToString("N"));

    public UpdateLockTests()
    {
        Directory.CreateDirectory(dataRoot);
    }

    public void Dispose()
    {
        Directory.Delete(dataRoot, recursive: true);
    }

    [Fact]
    public void The_lock_is_in_the_folder_above_the_app_folder()
    {
        UpdateLock.PathFor(Path.Combine(dataRoot, "app")).ShouldBe(Path.Combine(dataRoot, "update.lock"));
        UpdateLock.PathFor(Path.Combine(dataRoot, "app") + Path.DirectorySeparatorChar).ShouldBe(Path.Combine(dataRoot, "update.lock"));
    }

    [Fact]
    public void No_file_means_no_update()
    {
        UpdateLock.IsHeld(Path.Combine(dataRoot, "update.lock")).ShouldBeFalse();
    }

    [Fact]
    public void A_file_the_updater_holds_open_with_no_sharing_means_an_update_runs()
    {
        var path = Path.Combine(dataRoot, "update.lock");
        using var held = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.DeleteOnClose);

        UpdateLock.IsHeld(path).ShouldBeTrue();
    }

    [Fact]
    public void The_lock_is_free_again_once_the_updater_closes_it()
    {
        var path = Path.Combine(dataRoot, "update.lock");
        var held = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.DeleteOnClose);
        held.Dispose();

        UpdateLock.IsHeld(path).ShouldBeFalse();
    }

    [Fact]
    public void A_stale_file_nobody_holds_is_not_a_running_update_and_is_left_alone()
    {
        var path = Path.Combine(dataRoot, "update.lock");
        File.WriteAllText(path, string.Empty);

        UpdateLock.IsHeld(path).ShouldBeFalse();

        File.Exists(path).ShouldBeTrue();
    }

    [Fact]
    public void Reading_the_lock_does_not_stop_the_updater_from_taking_it()
    {
        var path = Path.Combine(dataRoot, "update.lock");
        File.WriteAllText(path, string.Empty);

        UpdateLock.IsHeld(path).ShouldBeFalse();

        using var taken = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.DeleteOnClose);
        taken.CanWrite.ShouldBeTrue();
    }
}
