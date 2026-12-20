using System;
using System.Buffers.Binary;
using Shouldly;
using Xunit;

namespace SessionInsights.Open.Tests;

// ListenerTable6.Parse on synthetic IPv6 buffers: every listening row on the port counts, whatever its address.
public sealed class ListenerTable6Tests
{
    private const ushort Port = 5180;

    [Fact]
    public void A_listener_on_the_ipv6_loopback_gives_its_process_id()
    {
        var table = TableBuilder6.Build(TableBuilder6.Listen(TableBuilder6.Loopback, Port, 4242));

        ListenerTable6.Parse(table, Port).ShouldBe([4242u]);
    }

    [Fact]
    public void A_listener_on_the_ipv6_any_address_gives_its_process_id()
    {
        var table = TableBuilder6.Build(TableBuilder6.Listen(TableBuilder6.AnyAddress, Port, 7));

        ListenerTable6.Parse(table, Port).ShouldBe([7u]);
    }

    [Fact]
    public void A_listener_on_another_port_is_not_returned()
    {
        ListenerTable6.Parse(TableBuilder6.Build(TableBuilder6.Listen(TableBuilder6.AnyAddress, Port + 1, 7)), Port).ShouldBeEmpty();
    }

    [Fact]
    public void A_row_that_is_not_listening_is_not_returned()
    {
        var row = new TableBuilder6.Row(TableBuilder.Established, TableBuilder6.AnyAddress, TableBuilder.NetworkPort(Port), 7);

        ListenerTable6.Parse(TableBuilder6.Build(row), Port).ShouldBeEmpty();
    }

    [Fact]
    public void Garbage_in_the_upper_sixteen_bits_of_the_port_field_still_matches()
    {
        var row = new TableBuilder6.Row(TableBuilder.Listen, TableBuilder6.AnyAddress, TableBuilder.NetworkPort(Port) | 0xABCD0000, 99);

        ListenerTable6.Parse(TableBuilder6.Build(row), Port).ShouldBe([99u]);
    }

    [Fact]
    public void A_port_in_host_byte_order_does_not_match()
    {
        var row = new TableBuilder6.Row(TableBuilder.Listen, TableBuilder6.AnyAddress, Port, 99);

        ListenerTable6.Parse(TableBuilder6.Build(row), Port).ShouldBeEmpty();
    }

    [Fact]
    public void An_empty_table_gives_nothing()
    {
        ListenerTable6.Parse(TableBuilder6.Build(), Port).ShouldBeEmpty();
    }

    [Fact]
    public void Two_matching_rows_give_both_process_ids()
    {
        var table = TableBuilder6.Build(
            TableBuilder6.Listen(TableBuilder6.Loopback, Port, 11),
            TableBuilder6.Listen(TableBuilder6.AnyAddress, Port + 1, 12),
            TableBuilder6.Listen(TableBuilder6.AnyAddress, Port, 13));

        ListenerTable6.Parse(table, Port).ShouldBe([11u, 13u]);
    }

    [Fact]
    public void A_count_larger_than_the_buffer_throws()
    {
        var table = TableBuilder6.Build(3, TableBuilder6.Listen(TableBuilder6.AnyAddress, Port, 1));

        Should.Throw<ArgumentException>(() => ListenerTable6.Parse(table, Port));
    }

    [Fact]
    public void A_buffer_shorter_than_its_header_throws()
    {
        Should.Throw<ArgumentException>(() => ListenerTable6.Parse(new byte[3], Port));
    }

    [Fact]
    public void A_buffer_that_ends_inside_a_row_throws()
    {
        var whole = TableBuilder6.Build(TableBuilder6.Listen(TableBuilder6.AnyAddress, Port, 1));

        Should.Throw<ArgumentException>(() => ListenerTable6.Parse(whole[..^1], Port));
    }

    [Fact]
    public void A_row_that_would_match_at_the_ipv4_offsets_but_not_at_the_ipv6_offsets_is_not_returned()
    {
        // State 2 at 0, 127.0.0.1 at 4, the port at 8, a process id at 20: a listening IPv4 row. At the IPv6 offsets the
        // state (48) is zero and the port (20) is the process id.
        var buffer = new byte[4 + TableBuilder6.RowSize];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, 1);
        var row = buffer.AsSpan(4);
        BinaryPrimitives.WriteUInt32LittleEndian(row, TableBuilder.Listen);
        TableBuilder.Loopback.CopyTo(row[4..]);
        BinaryPrimitives.WriteUInt32LittleEndian(row[8..], TableBuilder.NetworkPort(Port));
        BinaryPrimitives.WriteUInt32LittleEndian(row[20..], 4242);

        ListenerTable6.Parse(buffer, Port).ShouldBeEmpty();
    }

    [Fact]
    public void A_row_that_matches_at_the_ipv6_offsets_is_not_read_at_the_ipv4_offsets()
    {
        // The same bytes at the IPv4 layout: the state is the first address bytes, so no IPv4 row listens.
        var table = TableBuilder6.Build(TableBuilder6.Listen(TableBuilder6.Loopback, Port, 4242));

        ListenerTable6.Parse(table, Port).ShouldBe([4242u]);
        ListenerTable.ParseAll(table, Port).ShouldBeEmpty();
    }
}
