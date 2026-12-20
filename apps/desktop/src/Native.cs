using System;
using System.Runtime.InteropServices;

namespace SessionInsights.Desktop;

// The Windows calls behind the listener lookup. Every import searches System32 only.
public static class Native
{
    public const uint NoError = 0;
    public const uint ErrorInsufficientBuffer = 122;

    private const int AfInet = 2;
    private const int AfInet6 = 23;
    private const int TcpTableOwnerPidListener = 3;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const int ImagePathCapacity = 32768;

    // A null buffer asks for the size. The size is the buffer's length on the way in.
    public static uint GetTcpTable(byte[]? buffer, ref int size) =>
        GetExtendedTcpTable(buffer, ref size, false, AfInet, TcpTableOwnerPidListener, 0);

    // The same call for the IPv6 table.
    public static uint GetTcp6Table(byte[]? buffer, ref int size) =>
        GetExtendedTcpTable(buffer, ref size, false, AfInet6, TcpTableOwnerPidListener, 0);

    // The path of a process, read with limited query rights. False when the process cannot be opened or the path does
    // not fit the buffer; the handle is always closed.
    public static bool TryGetImagePath(uint processId, out string? path)
    {
        path = null;
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            return QueryPath(handle, out path);
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    // The path of this process, read through the same call as the listeners' paths.
    public static string? OwnImagePath() => QueryPath(GetCurrentProcess(), out var path) ? path : null;

    // The raw line the process was created with. Environment.CommandLine is rebuilt from the parsed arguments (no quotes,
    // and the dll path for an apphost), so it is read from Windows itself.
    public static string ReadRawCommandLine() => Marshal.PtrToStringUni(GetCommandLineW()) ?? string.Empty;

    private static bool QueryPath(IntPtr handle, out string? path)
    {
        path = null;
        var buffer = new char[ImagePathCapacity];
        var length = (uint)buffer.Length;
        if (!QueryFullProcessImageNameW(handle, 0, buffer, ref length) || length == 0 || length >= buffer.Length)
        {
            return false;
        }

        path = new string(buffer, 0, (int)length);
        return true;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint GetExtendedTcpTable(
        byte[]? table,
        ref int size,
        [MarshalAs(UnmanagedType.Bool)] bool order,
        int addressFamily,
        int tableClass,
        uint reserved);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr GetCurrentProcess();

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, char[] exeName, ref uint size);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr GetCommandLineW();
}
