using System;
using System.IO;
using System.Linq;

namespace SessionInsights.Open;

// The native table call: a null buffer asks for the size. Returns the Windows error code (0 is NO_ERROR).
internal delegate uint TableCall(byte[]? buffer, ref int size);

// The executable path of a process, or false when it cannot be read (including a buffer that is too small).
internal delegate bool ImagePathCall(uint processId, out string? path);

// Answers None, Installed or Other for the port. Every listening row on the port counts, in either address family: only
// the installed server on 127.0.0.1 reads as Installed. Every failure, of any call, is Other, never None or Installed.
internal sealed class ListenerReader
{
    private const int Slack = 4096;
    private const string ServerFileName = "SessionInsights.Web.exe";

    private readonly TableCall table;
    private readonly TableCall? table6;
    private readonly ImagePathCall imagePath;
    private readonly Func<string?> ownImagePath;

    // Reads the IPv4 table only.
    public ListenerReader(TableCall table, ImagePathCall imagePath, Func<string?> ownImagePath)
        : this(table, null, imagePath, ownImagePath)
    {
    }

    // Reads the IPv4 table and, when there is one, the IPv6 table.
    public ListenerReader(TableCall table, TableCall? table6, ImagePathCall imagePath, Func<string?> ownImagePath)
    {
        this.table = table;
        this.table6 = table6;
        this.imagePath = imagePath;
        this.ownImagePath = ownImagePath;
    }

    public ListenerState Read(ushort port)
    {
        try
        {
            var buffer = ReadTable(table);
            if (buffer is null)
            {
                return ListenerState.Other;
            }

            var rows = ListenerTable.ParseAll(buffer, port);
            if (rows.Any(row => !row.OnLoopback))
            {
                return ListenerState.Other;
            }

            if (table6 is not null)
            {
                var buffer6 = ReadTable(table6);
                if (buffer6 is null || ListenerTable6.Parse(buffer6, port).Count > 0)
                {
                    return ListenerState.Other;
                }
            }

            if (rows.Count == 0)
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
            foreach (var row in rows)
            {
                if (!imagePath(row.ProcessId, out var path)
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

    // The table bytes, or null when a call failed. The table can grow between the two calls; the second call is not
    // retried, and its failure is a failure.
    private static byte[]? ReadTable(TableCall call)
    {
        var size = 0;
        if (call(null, ref size) != Native.ErrorInsufficientBuffer || size < 0)
        {
            return null;
        }

        var buffer = new byte[size + Slack];
        size = buffer.Length;
        if (call(buffer, ref size) != Native.NoError || size < 0 || size > buffer.Length)
        {
            return null;
        }

        return buffer[..size];
    }
}
