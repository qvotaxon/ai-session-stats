using System;
using System.IO;

namespace SessionInsights.App;

// The update lock of the updater (scripts/update-release.ps1): <data root>\update.lock, created with no sharing and
// deleted when the updater's handle closes, so the file exists only while an update runs. The data root is the folder
// above the app folder, as the updater computes it.
internal static class UpdateLock
{
    public const string FileName = "update.lock";

    public static string PathFor(string appFolder)
    {
        var dataRoot = Path.GetDirectoryName(appFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return Path.Combine(string.IsNullOrEmpty(dataRoot) ? appFolder : dataRoot, FileName);
    }

    // True while an update holds the lock. A missing file means no update. The file is opened only when it exists, with
    // the sharing the updater's own open cannot clash with: an open that fails on a sharing violation means the updater
    // holds it, and an open that succeeds is a stale file, which is closed again at once.
    public static bool IsHeld(string lockPath)
    {
        try
        {
            if (!File.Exists(lockPath))
            {
                return false;
            }

            using var stream = new FileStream(lockPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return false;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }
        catch (IOException)
        {
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
