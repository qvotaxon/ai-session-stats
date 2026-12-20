using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace SessionInsights.Desktop;

// Reads a MIB_TCP6TABLE_OWNER_PID buffer (GetExtendedTcpTable with AF_INET6, TCP_TABLE_OWNER_PID_LISTENER): a DWORD row
// count, then 56-byte MIB_TCP6ROW_OWNER_PID rows. Offsets: local address 0 (16 bytes), local scope 16, local port 20,
// remote address 24, remote scope 40, remote port 44, state 48, owning process id 52.
public static class ListenerTable6
{
    private const int HeaderSize = 4;
    private const int RowSize = 56;
    private const uint ListenState = 2;

    // The owning process ids of every row that listens at the port, whatever its address: no IPv6 address is 127.0.0.1.
    // A buffer that cannot hold what its own row count says throws.
    public static IReadOnlyList<uint> Parse(byte[] buffer, ushort port)
    {
        if (buffer.Length < HeaderSize)
        {
            throw new ArgumentException("The table is shorter than its header.", nameof(buffer));
        }

        var count = BinaryPrimitives.ReadUInt32LittleEndian(buffer);
        if (count > (uint)((buffer.Length - HeaderSize) / RowSize))
        {
            throw new ArgumentException("The table holds fewer rows than it says.", nameof(buffer));
        }

        var processIds = new List<uint>();
        for (var index = 0; index < count; index++)
        {
            var row = buffer.AsSpan(HeaderSize + (index * RowSize), RowSize);
            // Only the lower 16 bits of the port field are defined: the upper bits can hold anything. The port is in
            // network byte order.
            var rawPort = (ushort)(BinaryPrimitives.ReadUInt32LittleEndian(row[20..]) & 0xFFFF);
            var localPort = BinaryPrimitives.ReverseEndianness(rawPort);
            if (BinaryPrimitives.ReadUInt32LittleEndian(row[48..]) == ListenState && localPort == port)
            {
                processIds.Add(BinaryPrimitives.ReadUInt32LittleEndian(row[52..]));
            }
        }

        return processIds;
    }
}
