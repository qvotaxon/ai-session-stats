using System;

namespace SessionInsights.Open;

// The native table call: a null buffer asks for the size. Returns the Windows error code (0 is NO_ERROR).
internal delegate uint TableCall(byte[]? buffer, ref int size);

// The executable path of a process, or false when it cannot be read (including a buffer that is too small).
internal delegate bool ImagePathCall(uint processId, out string? path);

// Answers None, Installed or Other for the port. Declaration only until the implementation step.
internal sealed class ListenerReader(TableCall table, ImagePathCall imagePath, Func<string?> ownImagePath)
{
    public ListenerState Read(ushort port) => throw new NotImplementedException();
}
