using System;
using Shouldly;
using Xunit;

namespace SessionInsights.Open.Tests;

// ListenerTable.Parse on synthetic buffers: no socket is opened.
public sealed class ListenerTableTests
{
    private const ushort Port = 5180;

    [Fact]
    public void A_loopback_listener_on_the_port_gives_its_process_id()
    {
        var table = TableBuilder.Build(TableBuilder.ListenOnLoopback(Port, 4242));

        ListenerTable.Parse(table, Port).ShouldBe([4242u]);
    }

    [Fact]
    public void A_listener_on_the_any_address_is_not_returned()
    {
        var table = TableBuilder.Build(new TableBuilder.Row(TableBuilder.Listen, TableBuilder.AnyAddress, TableBuilder.NetworkPort(Port), 7));

        ListenerTable.Parse(table, Port).ShouldBeEmpty();
    }

    [Fact]
    public void A_listener_on_another_port_is_not_returned()
    {
        var table = TableBuilder.Build(TableBuilder.ListenOnLoopback(Port + 1, 7));

        ListenerTable.Parse(table, Port).ShouldBeEmpty();
    }

    [Fact]
    public void Garbage_in_the_upper_sixteen_bits_of_the_port_field_still_matches()
    {
        var raw = TableBuilder.NetworkPort(Port) | 0xABCD0000;
        var table = TableBuilder.Build(new TableBuilder.Row(TableBuilder.Listen, TableBuilder.Loopback, raw, 99));

        ListenerTable.Parse(table, Port).ShouldBe([99u]);
    }

    [Fact]
    public void A_port_whose_lower_sixteen_bits_differ_does_not_match_whatever_the_upper_bits_say()
    {
        // The upper bits hold the wanted port; the lower bits hold another one.
        var raw = (TableBuilder.NetworkPort(Port) << 16) | TableBuilder.NetworkPort(Port + 1);
        var table = TableBuilder.Build(new TableBuilder.Row(TableBuilder.Listen, TableBuilder.Loopback, raw, 99));

        ListenerTable.Parse(table, Port).ShouldBeEmpty();
    }

    [Fact]
    public void A_port_in_host_byte_order_does_not_match()
    {
        var table = TableBuilder.Build(new TableBuilder.Row(TableBuilder.Listen, TableBuilder.Loopback, Port, 99));

        ListenerTable.Parse(table, Port).ShouldBeEmpty();
    }

    [Fact]
    public void A_row_that_is_not_listening_is_not_returned()
    {
        var table = TableBuilder.Build(new TableBuilder.Row(TableBuilder.Established, TableBuilder.Loopback, TableBuilder.NetworkPort(Port), 99));

        ListenerTable.Parse(table, Port).ShouldBeEmpty();
    }

    [Fact]
    public void Two_matching_rows_give_both_process_ids()
    {
        var table = TableBuilder.Build(
            TableBuilder.ListenOnLoopback(Port, 11),
            TableBuilder.ListenOnLoopback(Port + 1, 12),
            TableBuilder.ListenOnLoopback(Port, 13));

        ListenerTable.Parse(table, Port).ShouldBe([11u, 13u]);
    }

    [Fact]
    public void A_table_with_no_rows_gives_an_empty_list()
    {
        ListenerTable.Parse(TableBuilder.Build(), Port).ShouldBeEmpty();
    }

    [Fact]
    public void A_row_count_larger_than_the_buffer_throws()
    {
        var table = TableBuilder.Build(3, TableBuilder.ListenOnLoopback(Port, 1));

        Should.Throw<Exception>(() => ListenerTable.Parse(table, Port)).ShouldNotBeOfType<NotImplementedException>();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void A_buffer_shorter_than_its_header_throws(int length)
    {
        Should.Throw<Exception>(() => ListenerTable.Parse(new byte[length], Port)).ShouldNotBeOfType<NotImplementedException>();
    }

    [Fact]
    public void A_buffer_that_ends_inside_a_row_throws()
    {
        var table = TableBuilder.Build(TableBuilder.ListenOnLoopback(Port, 1));

        Should.Throw<Exception>(() => ListenerTable.Parse(table[..^5], Port)).ShouldNotBeOfType<NotImplementedException>();
    }
}
