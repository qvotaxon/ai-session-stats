using System;
using Shouldly;
using Xunit;

namespace SessionInsights.Open.Tests;

// ListenerReader over both address families: every listening row on the port counts, and a failed read of either table is Other.
public sealed class ListenerReaderBothTablesTests
{
    private const ushort Port = 5180;
    private const uint ServerProcess = 4242;
    private const string OwnPath = @"C:\Apps\SessionInsights\SessionInsights.Open.exe";
    private const string ServerPath = @"C:\Apps\SessionInsights\SessionInsights.Web.exe";

    private sealed class FakeTable(byte[] table, uint first = Native.ErrorInsufficientBuffer, uint second = Native.NoError, bool throws = false)
    {
        public int Calls { get; private set; }

        public uint Call(byte[]? buffer, ref int size)
        {
            Calls++;
            if (throws)
            {
                throw new InvalidOperationException("table call failed");
            }

            if (buffer is null)
            {
                size = table.Length;
                return first;
            }

            if (second == Native.NoError)
            {
                table.CopyTo(buffer, 0);
            }

            size = table.Length;
            return second;
        }
    }

    private static ListenerState Read(FakeTable v4, FakeTable? v6) =>
        new ListenerReader(v4.Call, v6 is null ? null : (TableCall)v6.Call, (uint _, out string? path) => { path = ServerPath; return true; }, () => OwnPath).Read(Port);

    private static FakeTable Installed() => new(TableBuilder.Build(TableBuilder.ListenOnLoopback(Port, ServerProcess)));

    private static FakeTable EmptyV6() => new(TableBuilder6.Build());

    [Fact]
    public void The_installed_server_with_an_empty_ipv6_table_is_installed()
    {
        var v6 = EmptyV6();

        Read(Installed(), v6).ShouldBe(ListenerState.Installed);
        v6.Calls.ShouldBe(2);
    }

    [Fact]
    public void Nothing_in_either_table_is_none()
    {
        Read(new FakeTable(TableBuilder.Build()), EmptyV6()).ShouldBe(ListenerState.None);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void An_ipv6_listener_on_the_port_is_other_even_next_to_the_installed_server(int which)
    {
        var address = which == 0 ? TableBuilder6.Loopback : TableBuilder6.AnyAddress;
        var v6 = new FakeTable(TableBuilder6.Build(TableBuilder6.Listen(address, Port, 9)));

        Read(Installed(), v6).ShouldBe(ListenerState.Other);
        Read(new FakeTable(TableBuilder.Build()), v6).ShouldBe(ListenerState.Other);
    }

    [Fact]
    public void An_ipv6_listener_on_another_port_does_not_count()
    {
        var v6 = new FakeTable(TableBuilder6.Build(TableBuilder6.Listen(TableBuilder6.AnyAddress, Port + 1, 9)));

        Read(Installed(), v6).ShouldBe(ListenerState.Installed);
    }

    [Theory]
    [InlineData(5u, 0u)]
    [InlineData(Native.ErrorInsufficientBuffer, 87u)]
    [InlineData(Native.ErrorInsufficientBuffer, Native.ErrorInsufficientBuffer)]
    public void A_failed_ipv6_call_is_other(uint first, uint second)
    {
        Read(Installed(), new FakeTable(TableBuilder6.Build(), first, second)).ShouldBe(ListenerState.Other);
    }

    [Fact]
    public void An_ipv6_call_that_throws_is_other()
    {
        Read(Installed(), new FakeTable(TableBuilder6.Build(), throws: true)).ShouldBe(ListenerState.Other);
    }

    [Fact]
    public void A_failed_ipv4_call_is_other_even_with_an_empty_ipv6_table()
    {
        Read(new FakeTable(TableBuilder.Build(), second: 87), EmptyV6()).ShouldBe(ListenerState.Other);
    }

    [Fact]
    public void An_ipv4_listener_on_another_address_is_other_with_either_constructor()
    {
        var any = new TableBuilder.Row(TableBuilder.Listen, TableBuilder.AnyAddress, TableBuilder.NetworkPort(Port), 7);
        var table = new FakeTable(TableBuilder.Build(any));

        Read(table, EmptyV6()).ShouldBe(ListenerState.Other);
        Read(new FakeTable(TableBuilder.Build(any)), null).ShouldBe(ListenerState.Other);
    }

    [Fact]
    public void The_three_argument_constructor_reads_only_the_ipv4_table()
    {
        var reader = new ListenerReader(Installed().Call, (uint _, out string? path) => { path = ServerPath; return true; }, () => OwnPath);

        reader.Read(Port).ShouldBe(ListenerState.Installed);
    }
}
