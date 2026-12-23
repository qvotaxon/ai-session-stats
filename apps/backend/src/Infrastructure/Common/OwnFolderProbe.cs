using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;
using SessionInsights.Application.Common;

namespace SessionInsights.Infrastructure.Common;

/// <summary>
/// Reads one folder on the real disk and applies the pure rules of <see cref="OwnFolderRules"/> (issue #511). Opens the folder by
/// handle without reading any content, follows links on purpose, resolves the folder and the token's profile to GUID final paths,
/// and reads the owner from the handle, so a link never stands in for its target. It uses the real disk on purpose, as
/// <c>UserOnlyFolderAccess</c> does: an owner cannot be faked. Fail closed: every expected failure is a refusal kind, and nothing is logged.
/// </summary>
public static class OwnFolderProbe
{
    /// <summary>The result for <paramref name="path"/>. Every expected failure (I/O, access, invalid state or argument, a native error, a security exception) is a refusal kind; any other exception type is a defect and is not caught.</summary>
    public static OwnFolderResult Check(string path) => Inspect(path).Kind;

    /// <summary>
    /// The result of <see cref="Check"/> and the final path of the folder itself (issue #657), from one observation. The same failures
    /// are refusal kinds with no final path.
    /// </summary>
    public static OwnFolderInspection Inspect(string path)
    {
        if (OwnFolderRules.CheckInput(path) is { } refused)
        {
            return new OwnFolderInspection(refused);
        }

        if (!OperatingSystem.IsWindows())
        {
            return new OwnFolderInspection(OwnFolderResult.OwnerUnknown);
        }

        try
        {
            return InspectOnWindows(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException
            or ExternalException or SecurityException)
        {
            return new OwnFolderInspection(OwnFolderResult.NotLocal);
        }
    }

    [SupportedOSPlatform("windows")]
    private static OwnFolderInspection InspectOnWindows(string path)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User?.Value;
        var administrators = OwnFolderRules.HoldsAdministrators(identity.Claims);

        // The profile is the token's, never USERPROFILE; GetFolderPath ignores the variable.
        var profile = Observe(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        var profileFinalPath = profile.Entry == OwnFolderEntry.Opened ? profile.FinalPath : null;

        var observation = ObserveWithAncestor(path);
        var result = OwnFolderRules.Classify(observation, profileFinalPath, user, administrators);
        return OwnFolderInspection.From(observation, profileFinalPath, result);
    }

    [SupportedOSPlatform("windows")]
    private static OwnFolderObservation ObserveWithAncestor(string path)
    {
        var observation = Observe(path);
        if (observation.Entry != OwnFolderEntry.NoEntry)
        {
            return observation;
        }

        // Walk up to the first entry that exists. Anything but "not found" on the way means the answer is not known.
        var current = Path.TrimEndingDirectorySeparator(path);
        while (Path.GetDirectoryName(current) is { Length: > 0 } parent)
        {
            current = Path.TrimEndingDirectorySeparator(parent);
            var attributes = NativeMethods.GetFileAttributesW(current);
            if (attributes == NativeMethods.InvalidFileAttributes)
            {
                var error = Marshal.GetLastWin32Error();
                if (error is NativeMethods.ErrorFileNotFound or NativeMethods.ErrorPathNotFound)
                {
                    continue;
                }

                return observation with { FirstExistingAncestor = new OwnFolderObservation(OwnFolderEntry.Unopenable) };
            }

            var ancestor = (attributes & NativeMethods.ReparsePoint) != 0 ? new OwnFolderObservation(OwnFolderEntry.ReparsePoint) : Observe(current);
            return observation with { FirstExistingAncestor = ancestor };
        }

        return observation;
    }

    /// <summary>
    /// Opens <paramref name="path"/> for the owner and the final path only. "Not found" counts as no entry only when
    /// <c>GetFileAttributesW</c>, which does not follow links, also finds nothing: a dangling link is an entry.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static OwnFolderObservation Observe(string path)
    {
        using var handle = NativeMethods.CreateFileW(
            path,
            NativeMethods.ReadControl | NativeMethods.FileReadAttributes,
            NativeMethods.ShareAll,
            IntPtr.Zero,
            NativeMethods.OpenExisting,
            NativeMethods.BackupSemantics,
            IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            var notFound = error is NativeMethods.ErrorFileNotFound or NativeMethods.ErrorPathNotFound;
            var entryExists = NativeMethods.GetFileAttributesW(path) != NativeMethods.InvalidFileAttributes;
            return new OwnFolderObservation(notFound && !entryExists ? OwnFolderEntry.NoEntry : OwnFolderEntry.Unopenable);
        }

        var finalPath = FinalPath(handle, NativeMethods.VolumeNameGuid);
        if (finalPath is null)
        {
            return new OwnFolderObservation(OwnFolderEntry.Unopenable);
        }

        return new OwnFolderObservation(OwnFolderEntry.Opened, finalPath, IsLocalFixed(finalPath), OwnerSid(handle));
    }

    /// <summary>The final path of an open handle in the form <paramref name="flags"/> asks for; null when it cannot be read.</summary>
    [SupportedOSPlatform("windows")]
    internal static string? FinalPath(SafeFileHandle handle, uint flags)
    {
        var buffer = new StringBuilder(512);
        var length = NativeMethods.GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, flags);
        if (length >= buffer.Capacity)
        {
            buffer = new StringBuilder((int)length + 1);
            length = NativeMethods.GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, flags);
        }

        return length == 0 || length >= buffer.Capacity ? null : buffer.ToString();
    }

    /// <summary>A GUID final path begins with the volume, <c>\\?\Volume{guid}\</c>; only such a volume that is a fixed drive is local.</summary>
    [SupportedOSPlatform("windows")]
    private static bool IsLocalFixed(string finalPath)
    {
        const string prefix = @"\\?\Volume{";
        if (!finalPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var end = finalPath.IndexOf('\\', prefix.Length - 1);
        var root = end < 0 ? finalPath + @"\" : finalPath[..(end + 1)];
        return NativeMethods.GetDriveTypeW(root) == NativeMethods.DriveFixed;
    }

    [SupportedOSPlatform("windows")]
    private static string? OwnerSid(SafeFileHandle handle)
    {
        var descriptor = IntPtr.Zero;
        try
        {
            var status = NativeMethods.GetSecurityInfo(
                handle,
                NativeMethods.SeFileObject,
                NativeMethods.OwnerSecurityInformation,
                out var owner,
                IntPtr.Zero,
                IntPtr.Zero,
                IntPtr.Zero,
                out descriptor);
            return status == 0 && owner != IntPtr.Zero ? new SecurityIdentifier(owner).Value : null;
        }
        finally
        {
            if (descriptor != IntPtr.Zero)
            {
                NativeMethods.LocalFree(descriptor);
            }
        }
    }
}
