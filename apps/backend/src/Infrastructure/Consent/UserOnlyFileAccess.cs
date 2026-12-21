using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace SessionInsights.Infrastructure.Consent;

/// <summary>Uses the real file system on purpose, as <c>UserOnlyFolderAccess</c> does: an access rule cannot be faked.</summary>
internal sealed class UserOnlyFileAccess : IConsentFileAccess
{
    public bool TryRestrictToCurrentUser(string file)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var security = new FileSecurity();
                security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
                security.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.FullControl, AccessControlType.Allow));
                new FileInfo(file).SetAccessControl(security);
            }
            else
            {
                File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException or InvalidOperationException)
        {
            return false;
        }
    }
}
