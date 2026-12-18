using System;

namespace SessionInsights.Open;

// The Windows calls behind the listener lookup. Declarations only until the implementation step.
internal static class Native
{
    public const uint NoError = 0;
    public const uint ErrorInsufficientBuffer = 122;

    public static uint GetTcpTable(byte[]? buffer, ref int size) => throw new NotImplementedException();

    public static bool TryGetImagePath(uint processId, out string? path) => throw new NotImplementedException();

    public static string? OwnImagePath() => throw new NotImplementedException();
}
