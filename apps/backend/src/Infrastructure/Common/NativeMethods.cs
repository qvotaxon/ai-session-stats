using System;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SessionInsights.Infrastructure.Common;

/// <summary>The Win32 calls of the folder probes, declared as in <c>apps/desktop/src/Native.cs</c>: system folder only, exact names.</summary>
internal static class NativeMethods
{
    internal const uint ReadControl = 0x00020000;
    internal const uint FileReadAttributes = 0x0080;
    internal const uint ShareAll = 0x7; // read, write and delete, so the open never blocks another process
    internal const uint OpenExisting = 3;
    internal const uint BackupSemantics = 0x02000000;
    internal const uint InvalidFileAttributes = 0xFFFFFFFF;
    internal const uint ReparsePoint = 0x400;
    internal const uint VolumeNameGuid = 0x1;
    internal const uint FileNameOpened = 0x8; // with no volume flag: the DOS name, \\?\C:\ or \\?\UNC\
    internal const uint DriveFixed = 3;
    internal const uint DriveRemote = 4;
    internal const uint SeFileObject = 1;
    internal const uint OwnerSecurityInformation = 1;
    internal const int ErrorFileNotFound = 2;
    internal const int ErrorPathNotFound = 3;

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern SafeFileHandle CreateFileW(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder path, uint size, uint flags);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern uint GetFileAttributesW(string fileName);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    internal static extern uint GetDriveTypeW(string rootPath);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", ExactSpelling = true)]
    internal static extern uint GetSecurityInfo(
        SafeFileHandle handle,
        uint objectType,
        uint securityInfo,
        out IntPtr owner,
        IntPtr group,
        IntPtr dacl,
        IntPtr sacl,
        out IntPtr securityDescriptor);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true)]
    internal static extern IntPtr LocalFree(IntPtr memory);
}
