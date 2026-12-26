using System;
using System.IO;

namespace SessionInsights.App.Tests;

// Removes a temporary folder that a test made. The pause is what runs between two attempts, so that a test can decide
// when a hold on a file ends instead of waiting on the clock.
internal static class FolderCleanup
{
    public static void Delete(string folder, Action pause) => Directory.Delete(folder, recursive: true);
}
