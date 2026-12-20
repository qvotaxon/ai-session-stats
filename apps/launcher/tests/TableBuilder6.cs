using System;
using System.Buffers.Binary;

namespace SessionInsights.Open.Tests;

// Builds MIB_TCP6TABLE_OWNER_PID buffers: a DWORD row count, then 56-byte MIB_TCP6ROW_OWNER_PID rows. Offsets: local
// address 0 (16 bytes), local scope 16, local port 20 (network order in the lower 16 bits), remote address 24 (16 bytes),
// remote scope 40, remote port 44, state 48, owning process id 52. All numbers are little-endian DWORDs.
internal static class TableBuilder6
{
    public const int RowSize = 56;

    public static readonly byte[] Loopback = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1];
    public static readonly byte[] AnyAddress = new byte[16];

    public readonly record struct Row(uint State, byte[] Address, uint RawPort, uint ProcessId);

    public static Row Listen(byte[] address, int port, uint processId) =>
        new(TableBuilder.Listen, address, TableBuilder.NetworkPort(port), processId);

    public static byte[] Build(params Row[] rows) => Build(rows.Length, rows);

    // The count in the header can differ from the number of rows that follow.
    public static byte[] Build(int declaredCount, params Row[] rows)
    {
        var buffer = new byte[4 + (rows.Length * RowSize)];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, (uint)declaredCount);
        for (var index = 0; index < rows.Length; index++)
        {
            var span = buffer.AsSpan(4 + (index * RowSize), RowSize);
            rows[index].Address.CopyTo(span);
            BinaryPrimitives.WriteUInt32LittleEndian(span[20..], rows[index].RawPort);
            BinaryPrimitives.WriteUInt32LittleEndian(span[48..], rows[index].State);
            BinaryPrimitives.WriteUInt32LittleEndian(span[52..], rows[index].ProcessId);
        }

        return buffer;
    }
}
