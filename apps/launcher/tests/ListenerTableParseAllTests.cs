using System;
using Shouldly;
using Xunit;

namespace SessionInsights.Open.Tests;

// ListenerTable.ParseAll on synthetic IPv4 buffers: every listening row on the port, flagged by whether it is on 127.0.0.1.
public sealed class ListenerTableParseAllTests
{
    private const ushort Port = 5180;
    private static readonly byte[] OtherLoopback = [0x7F, 0x00, 0x00, 0x02];

    [Fact]
    public void A_loopback_listener_is_flagged_as_on_the_loopback_address()
    {
        var table = TableBuilder.Build(TableBuilder.ListenOnLoopback(Port, 4242));

        ListenerTable.ParseAll(table, Port).ShouldBe([new ListenerRow(4242, true)]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_listener_on_another_address_is_returned_and_flagged_as_not_on_the_loopback_address(int which)
    {
        var address = which == 0 ? TableBuilder.AnyAddress : OtherLoopback;
        var table = TableBuilder.Build(new TableBuilder.Row(TableBuilder.Listen, address, TableBuilder.NetworkPort(Port), 7));

        ListenerTable.ParseAll(table, Port).ShouldBe([new ListenerRow(7, false)]);
    }

    [Fact]
    public void A_listener_on_another_port_is_not_returned()
    {
        ListenerTable.ParseAll(TableBuilder.Build(TableBuilder.ListenOnLoopback(Port + 1, 7)), Port).ShouldBeEmpty();
    }

    [Fact]
    public void A_row_that_is_not_listening_is_not_returned()
    {
        var row = new TableBuilder.Row(TableBuilder.Established, TableBuilder.Loopback, TableBuilder.NetworkPort(Port), 99);

        ListenerTable.ParseAll(TableBuilder.Build(row), Port).ShouldBeEmpty();
    }

    [Fact]
    public void Garbage_in_the_upper_sixteen_bits_of_the_port_field_still_matches()
    {
        var raw = TableBuilder.NetworkPort(Port) | 0xABCD0000;
        var row = new TableBuilder.Row(TableBuilder.Listen, TableBuilder.Loopback, raw, 99);

        ListenerTable.ParseAll(TableBuilder.Build(row), Port).ShouldBe([new ListenerRow(99, true)]);
    }

    [Fact]
    public void A_port_in_host_byte_order_does_not_match()
    {
        var row = new TableBuilder.Row(TableBuilder.Listen, TableBuilder.Loopback, Port, 99);

        ListenerTable.ParseAll(TableBuilder.Build(row), Port).ShouldBeEmpty();
    }

    [Fact]
    public void An_empty_table_gives_nothing()
    {
        ListenerTable.ParseAll(TableBuilder.Build(), Port).ShouldBeEmpty();
    }

    [Fact]
    public void Two_matching_rows_give_both()
    {
        var table = TableBuilder.Build(TableBuilder.ListenOnLoopback(Port, 1), TableBuilder.ListenOnLoopback(Port, 2));

        ListenerTable.ParseAll(table, Port).ShouldBe([new ListenerRow(1, true), new ListenerRow(2, true)]);
    }

    [Fact]
    public void A_count_larger_than_the_buffer_throws()
    {
        var table = TableBuilder.Build(3, TableBuilder.ListenOnLoopback(Port, 1));

        Should.Throw<ArgumentException>(() => ListenerTable.ParseAll(table, Port));
    }

    [Fact]
    public void A_buffer_shorter_than_its_header_throws()
    {
        Should.Throw<ArgumentException>(() => ListenerTable.ParseAll(new byte[3], Port));
    }

    [Fact]
    public void A_buffer_that_ends_inside_a_row_throws()
    {
        var whole = TableBuilder.Build(TableBuilder.ListenOnLoopback(Port, 1));

        Should.Throw<ArgumentException>(() => ListenerTable.ParseAll(whole[..^1], Port));
    }

    [Fact]
    public void Parse_still_returns_only_the_loopback_rows()
    {
        var table = TableBuilder.Build(
            TableBuilder.ListenOnLoopback(Port, 1),
            new TableBuilder.Row(TableBuilder.Listen, TableBuilder.AnyAddress, TableBuilder.NetworkPort(Port), 2));

        ListenerTable.Parse(table, Port).ShouldBe([1u]);
    }
}
