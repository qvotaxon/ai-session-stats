using System;
using System.IO;

namespace SessionInsights.App.Tests;

// Removes a temporary folder that a test made. A file in it can still be held for a moment, so the delete is tried a
// limited number of times and the last failure is thrown. The pause is what runs between two attempts, so that a test
// can decide when a hold on a file ends instead of waiting on the clock.
internal static class FolderCleanup
{
    private const int Attempts = 10;

    public static void Delete(string folder, Action pause)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
                return;
            }
            catch (Exception exception) when (attempt < Attempts && exception is IOException or UnauthorizedAccessException)
            {
                pause();
            }
        }
    }
}
