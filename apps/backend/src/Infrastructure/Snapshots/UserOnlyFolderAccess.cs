using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace SessionInsights.Infrastructure.Snapshots;

/// <summary>Restricts the <c>snapshots/</c> folder to the current user. Files and folders created in it afterwards inherit the restriction.</summary>
internal interface ISnapshotFolderAccess
{
    /// <summary>False when the restriction could not be set; the store then writes nothing and reports the state.</summary>
    bool TryRestrictToCurrentUser(string folder);
}

/// <summary>
/// Uses the real file system on purpose, as <c>ApiTokenProvider</c> does: an access rule cannot be faked. On Windows the folder
/// gets one inheritable rule, full control for the current user, and no inherited rules. Elsewhere the mode is owner only.
/// </summary>
internal sealed class UserOnlyFolderAccess : ISnapshotFolderAccess
{
    public bool TryRestrictToCurrentUser(string folder)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var security = new DirectorySecurity();
                security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
                security.AddAccessRule(new FileSystemAccessRule(
                    WindowsIdentity.GetCurrent().User!,
                    FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None,
                    AccessControlType.Allow));
                new DirectoryInfo(folder).SetAccessControl(security);
            }
            else
            {
                File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException or InvalidOperationException)
        {
            return false;
        }
    }
}
