using System;
using System.Buffers.Binary;

namespace SessionInsights.Open.Tests;

// Builds MIB_TCPTABLE_OWNER_PID buffers: a DWORD row count, then 24-byte MIB_TCPROW_OWNER_PID rows (state, local address,
// local port, remote address, remote port, owning process id), all little-endian DWORDs.
internal static class TableBuilder
{
    public const uint Listen = 2;
    public const uint Established = 5;
    public const int RowSize = 24;

    public static readonly byte[] Loopback = [0x7F, 0x00, 0x00, 0x01];
    public static readonly byte[] AnyAddress = [0x00, 0x00, 0x00, 0x00];

    public readonly record struct Row(uint State, byte[] Address, uint RawPort, uint ProcessId);

    // The port in network byte order, in the lower 16 bits of a DWORD.
    public static uint NetworkPort(int port) => (uint)(((port & 0xFF) << 8) | (port >> 8));

    public static Row ListenOnLoopback(int port, uint processId) =>
        new(Listen, Loopback, NetworkPort(port), processId);

    public static byte[] Build(params Row[] rows) => Build(rows.Length, rows);

    // The count in the header can differ from the number of rows that follow.
    public static byte[] Build(int declaredCount, params Row[] rows)
    {
        var buffer = new byte[4 + (rows.Length * RowSize)];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, (uint)declaredCount);
        for (var index = 0; index < rows.Length; index++)
        {
            var span = buffer.AsSpan(4 + (index * RowSize), RowSize);
            BinaryPrimitives.WriteUInt32LittleEndian(span, rows[index].State);
            rows[index].Address.CopyTo(span[4..]);
            BinaryPrimitives.WriteUInt32LittleEndian(span[8..], rows[index].RawPort);
            BinaryPrimitives.WriteUInt32LittleEndian(span[20..], rows[index].ProcessId);
        }

        return buffer;
    }
}
