using System;
using System.IO;
using Shouldly;
using Xunit;

namespace SessionInsights.App.Tests;

// Windows only: elsewhere an open file does not stop its folder from being deleted.
public sealed class FolderCleanupTests
{
    [Fact]
    public void A_folder_with_a_briefly_held_file_is_removed_once_the_hold_ends()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "An open file blocks deletion on Windows only.");
        var folder = Directory.CreateTempSubdirectory("si-app-cleanup-").FullName;
        var file = Path.Combine(folder, "held.exe");
        File.WriteAllText(file, "held");
        using var hold = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);

        try
        {
            FolderCleanup.Delete(folder, pause: hold.Dispose);

            Directory.Exists(folder).ShouldBeFalse();
        }
        finally
        {
            hold.Dispose();
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}
