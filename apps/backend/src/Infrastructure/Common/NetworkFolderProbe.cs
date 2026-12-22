using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;

namespace SessionInsights.Infrastructure.Common;

/// <summary>
/// Whether the data root is on a network location (issue #635), which chooses a consent text variant and nothing else: the
/// own-sessions check is <see cref="OwnFolderProbe"/>. A UNC name, a mapped network drive, or a link that leads to a share. A location
/// that cannot be read counts as not network, because no answer can be recorded in such a data root either. Nothing is logged.
/// </summary>
public static class NetworkFolderProbe
{
    private static readonly string[] DevicePrefixes = [@"\\?\", @"\\.\", @"\??\"];

    /// <summary>The name alone says network: <c>\\server\share</c>, or <c>UNC</c> behind a device prefix. Either slash, any case.</summary>
    public static bool IsNetworkName(string path)
    {
        var name = path.Replace('/', '\\');
        var prefix = DevicePrefixes.FirstOrDefault(p => name.StartsWith(p, StringComparison.Ordinal));
        return prefix is null
            ? name.Length > 2 && name.StartsWith(@"\\", StringComparison.Ordinal) && name[2] != '\\'
            : name[prefix.Length..].StartsWith(@"UNC\", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether <paramref name="path"/> is on a network location. A UNC name is answered without touching the disk or the network.</summary>
    public static bool IsNetwork(string path)
    {
        if (IsNetworkName(path))
        {
            return true;
        }

        try
        {
            return OperatingSystem.IsWindows() && IsNetworkOnWindows(Path.GetFullPath(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException
            or ExternalException or SecurityException)
        {
            return false;
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool IsNetworkOnWindows(string fullPath)
    {
        if (IsNetworkName(fullPath))
        {
            return true;
        }

        // A mapped drive letter. GetDriveTypeW needs the trailing backslash.
        if (Path.GetPathRoot(fullPath) is { Length: > 0 } root
            && NativeMethods.GetDriveTypeW(Path.TrimEndingDirectorySeparator(root) + @"\") == NativeMethods.DriveRemote)
        {
            return true;
        }

        return FinalPathOfNearest(fullPath) is { } finalPath && IsNetworkName(finalPath);
    }

    /// <summary>
    /// The DOS final path of <paramref name="path"/>, or of the nearest folder above it that exists, with every link followed; null when
    /// it cannot be read. The name as opened is asked for, because the normalised name fails over SMB when a parent is not readable.
    /// </summary>
    [SupportedOSPlatform("windows")]
    internal static string? FinalPathOfNearest(string path)
    {
        for (var current = path; current is { Length: > 0 }; current = Path.GetDirectoryName(current))
        {
            using var handle = NativeMethods.CreateFileW(
                current,
                NativeMethods.FileReadAttributes,
                NativeMethods.ShareAll,
                IntPtr.Zero,
                NativeMethods.OpenExisting,
                NativeMethods.BackupSemantics,
                IntPtr.Zero);
            if (!handle.IsInvalid)
            {
                return OwnFolderProbe.FinalPath(handle, NativeMethods.FileNameOpened);
            }

            if (Marshal.GetLastWin32Error() is not (NativeMethods.ErrorFileNotFound or NativeMethods.ErrorPathNotFound))
            {
                return null;
            }
        }

        return null;
    }
}
