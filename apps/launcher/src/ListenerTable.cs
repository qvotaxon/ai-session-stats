using System;
using System.Collections.Generic;

namespace SessionInsights.Open;

// Reads a MIB_TCPTABLE_OWNER_PID buffer (GetExtendedTcpTable, TCP_TABLE_OWNER_PID_LISTENER). Declaration only until the
// implementation step: the tests describe the behaviour.
internal static class ListenerTable
{
    // The owning process ids of the rows that listen on 127.0.0.1 at the port. A buffer that cannot hold what its own
    // row count says throws.
    public static IReadOnlyList<uint> Parse(byte[] buffer, ushort port) => throw new NotImplementedException();
}
