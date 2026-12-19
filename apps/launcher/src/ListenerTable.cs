using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

namespace SessionInsights.Open;

// A listening row on the port: its owning process, and whether it is bound to 127.0.0.1.
internal readonly record struct ListenerRow(uint ProcessId, bool OnLoopback);

// Reads a MIB_TCPTABLE_OWNER_PID buffer (GetExtendedTcpTable, TCP_TABLE_OWNER_PID_LISTENER): a DWORD row count, then
// 24-byte MIB_TCPROW_OWNER_PID rows (state, local address, local port, remote address, remote port, owning process id).
internal static class ListenerTable
{
    private const int HeaderSize = 4;
    private const int RowSize = 24;
    private const uint ListenState = 2;
    private const uint LoopbackAddress = 0x0100007F;

    // The owning process ids of the rows that listen on 127.0.0.1 at the port. A buffer that cannot hold what its own
    // row count says throws.
    public static IReadOnlyList<uint> Parse(byte[] buffer, ushort port) =>
        [.. ParseAll(buffer, port).Where(row => row.OnLoopback).Select(row => row.ProcessId)];

    // Every row that listens at the port, whatever its address. A buffer that cannot hold what its own row count says
    // throws.
    public static IReadOnlyList<ListenerRow> ParseAll(byte[] buffer, ushort port)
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

        var rows = new List<ListenerRow>();
        for (var index = 0; index < count; index++)
        {
            var row = buffer.AsSpan(HeaderSize + (index * RowSize), RowSize);
            var state = BinaryPrimitives.ReadUInt32LittleEndian(row);
            var address = BinaryPrimitives.ReadUInt32LittleEndian(row[4..]);
            // Only the lower 16 bits of the port field are defined: the upper bits can hold anything. The port is in
            // network byte order.
            var rawPort = (ushort)(BinaryPrimitives.ReadUInt32LittleEndian(row[8..]) & 0xFFFF);
            var localPort = BinaryPrimitives.ReverseEndianness(rawPort);
            if (state == ListenState && localPort == port)
            {
                rows.Add(new ListenerRow(BinaryPrimitives.ReadUInt32LittleEndian(row[20..]), address == LoopbackAddress));
            }
        }

        return rows;
    }
}
