using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using Shouldly;
using Xunit;

namespace SessionInsights.Open.Tests;

// The shared listener-row vectors, run through the reader with both tables built from the rows.
public sealed class ListenerRowVectorsTests
{
    private const ushort Port = 5180;
    private const string OwnPath = @"C:\Apps\SessionInsights\SessionInsights.Open.exe";
    private const string ServerPath = @"C:\Apps\SessionInsights\SessionInsights.Web.exe";

    public static IEnumerable<object[]> Cases => LauncherVectors.ListenerRows.Select(row => new object[] { row.Case });

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_vector_reads_as_the_state_it_names(string name)
    {
        var vector = LauncherVectors.ListenerRows.Single(row => row.Case == name);
        var v4 = new List<TableBuilder.Row>();
        var v6 = new List<TableBuilder6.Row>();
        var processes = new Dictionary<uint, string>();
        uint next = 100;
        foreach (var (address, process) in vector.Rows)
        {
            var id = next++;
            processes[id] = process;
            var ip = IPAddress.Parse(address);
            if (ip.AddressFamily == AddressFamily.InterNetwork)
            {
                v4.Add(new TableBuilder.Row(TableBuilder.Listen, ip.GetAddressBytes(), TableBuilder.NetworkPort(Port), id));
            }
            else
            {
                v6.Add(TableBuilder6.Listen(ip.GetAddressBytes(), Port, id));
            }
        }

        var table4 = TableBuilder.Build([.. v4]);
        var table6 = TableBuilder6.Build([.. v6]);
        var reader = new ListenerReader(
            (byte[]? buffer, ref int size) => Serve(table4, buffer, ref size),
            (byte[]? buffer, ref int size) => Serve(table6, buffer, ref size),
            (uint id, out string? path) =>
            {
                path = processes[id] == "installed" ? ServerPath : @"C:\Other\tool.exe";
                return processes[id] != "unreadable";
            },
            () => OwnPath);

        reader.Read(Port).ShouldBe(LauncherVectors.State(vector.Expected), name);
    }

    private static uint Serve(byte[] table, byte[]? buffer, ref int size)
    {
        if (buffer is null)
        {
            size = table.Length;
            return Native.ErrorInsufficientBuffer;
        }

        table.CopyTo(buffer, 0);
        size = table.Length;
        return Native.NoError;
    }
}
