using System;
using System.IO;

namespace SessionInsights.Open;

// The native table call: a null buffer asks for the size. Returns the Windows error code (0 is NO_ERROR).
internal delegate uint TableCall(byte[]? buffer, ref int size);

// The executable path of a process, or false when it cannot be read (including a buffer that is too small).
internal delegate bool ImagePathCall(uint processId, out string? path);

// Answers None, Installed or Other for the port. Every failure, of any call, is Other, never None or Installed.
internal sealed class ListenerReader(TableCall table, ImagePathCall imagePath, Func<string?> ownImagePath)
{
    private const int Slack = 4096;
    private const string ServerFileName = "SessionInsights.Web.exe";

    public ListenerState Read(ushort port)
    {
        try
        {
            var size = 0;
            if (table(null, ref size) != Native.ErrorInsufficientBuffer || size < 0)
            {
                return ListenerState.Other;
            }

            // The table can grow between the two calls; the second call is not retried, and its failure is Other.
            var buffer = new byte[size + Slack];
            size = buffer.Length;
            if (table(buffer, ref size) != Native.NoError || size < 0 || size > buffer.Length)
            {
                return ListenerState.Other;
            }

            var processIds = ListenerTable.Parse(buffer[..size], port);
            if (processIds.Count == 0)
            {
                return ListenerState.None;
            }

            var own = ownImagePath();
            var folder = string.IsNullOrEmpty(own) ? null : Path.GetDirectoryName(own);
            if (string.IsNullOrEmpty(folder))
            {
                return ListenerState.Other;
            }

            var expected = Path.Combine(folder, ServerFileName);
            foreach (var processId in processIds)
            {
                if (!imagePath(processId, out var path)
                    || string.IsNullOrEmpty(path)
                    || !string.Equals(path, expected, StringComparison.OrdinalIgnoreCase))
                {
                    return ListenerState.Other;
                }
            }

            return ListenerState.Installed;
        }
        catch (Exception)
        {
            return ListenerState.Other;
        }
    }
}
