using System;
using System.Collections.Generic;
using Shouldly;
using Xunit;

namespace SessionInsights.Open.Tests;

// ListenerReader over fake native calls: what each failure answers, and where the expected server path comes from.
public sealed class ListenerReaderTests
{
    private const ushort Port = 5180;
    private const uint ServerProcess = 4242;
    private const string OwnPath = @"C:\Apps\SessionInsights\SessionInsights.Open.exe";
    private const string ServerPath = @"C:\Apps\SessionInsights\SessionInsights.Web.exe";

    private sealed class Fake
    {
        public byte[] Table { get; set; } = TableBuilder.Build(TableBuilder.ListenOnLoopback(Port, ServerProcess));
        public uint FirstResult { get; set; } = Native.ErrorInsufficientBuffer;
        public uint SecondResult { get; set; } = Native.NoError;
        public Func<uint, (bool Ok, string? Path)> ImagePath { get; set; } = _ => (true, ServerPath);
        public Func<string?> Own { get; set; } = () => OwnPath;
        public bool TableThrows { get; set; }
        public int TableCalls { get; private set; }
        public int SizeAskedFirst { get; private set; }
        public int BufferLengthSecond { get; private set; }
        public List<uint> PathAsked { get; } = [];

        public ListenerState Read()
        {
            var reader = new ListenerReader(CallTable, CallImagePath, () => Own());
            return reader.Read(Port);
        }

        private uint CallTable(byte[]? buffer, ref int size)
        {
            TableCalls++;
            if (TableThrows)
            {
                throw new InvalidOperationException("table call failed");
            }

            if (TableCalls == 1)
            {
                buffer.ShouldBeNull();
                size = Table.Length;
                SizeAskedFirst = size;
                return FirstResult;
            }

            buffer.ShouldNotBeNull();
            BufferLengthSecond = buffer.Length;
            if (SecondResult == Native.NoError)
            {
                Table.CopyTo(buffer, 0);
            }

            size = Table.Length;
            return SecondResult;
        }

        private bool CallImagePath(uint processId, out string? path)
        {
            PathAsked.Add(processId);
            var (ok, value) = ImagePath(processId);
            path = value;
            return ok;
        }
    }

    [Fact]
    public void A_table_with_no_listener_on_the_port_is_none()
    {
        var fake = new Fake { Table = TableBuilder.Build(TableBuilder.ListenOnLoopback(Port + 1, 5)) };

        fake.Read().ShouldBe(ListenerState.None);
        fake.PathAsked.ShouldBeEmpty();
    }

    [Fact]
    public void An_empty_table_is_none()
    {
        new Fake { Table = TableBuilder.Build() }.Read().ShouldBe(ListenerState.None);
    }

    [Fact]
    public void The_installed_server_as_the_only_listener_is_installed()
    {
        var fake = new Fake();

        fake.Read().ShouldBe(ListenerState.Installed);
        fake.PathAsked.ShouldBe([ServerProcess]);
    }

    [Fact]
    public void The_path_comparison_ignores_case()
    {
        new Fake { ImagePath = _ => (true, ServerPath.ToUpperInvariant()) }.Read().ShouldBe(ListenerState.Installed);
    }

    [Fact]
    public void A_listener_at_another_path_is_other()
    {
        new Fake { ImagePath = _ => (true, @"C:\Elsewhere\SessionInsights.Web.exe") }.Read().ShouldBe(ListenerState.Other);
    }

    [Fact]
    public void One_listener_that_is_not_the_installed_server_among_several_is_other()
    {
        var fake = new Fake
        {
            Table = TableBuilder.Build(TableBuilder.ListenOnLoopback(Port, 1), TableBuilder.ListenOnLoopback(Port, 2)),
            ImagePath = id => (true, id == 1 ? ServerPath : @"C:\Other\tool.exe"),
        };

        fake.Read().ShouldBe(ListenerState.Other);
    }

    [Fact]
    public void An_image_path_that_cannot_be_read_is_other()
    {
        new Fake { ImagePath = _ => (false, null) }.Read().ShouldBe(ListenerState.Other);
    }

    [Fact]
    public void An_image_path_buffer_that_is_too_small_is_other_never_installed()
    {
        // The read reports failure and leaves a truncated path behind.
        new Fake { ImagePath = _ => (false, ServerPath) }.Read().ShouldBe(ListenerState.Other);
    }

    [Fact]
    public void An_image_path_call_that_throws_is_other()
    {
        new Fake { ImagePath = _ => throw new InvalidOperationException("no path") }.Read().ShouldBe(ListenerState.Other);
    }

    [Fact]
    public void The_expected_server_path_comes_from_the_own_image_seam_in_its_folder()
    {
        // OwnPath is not this test process's path, so only the seam can make this Installed.
        var fake = new Fake { Own = () => @"D:\Somewhere Else\SessionInsights.Open.exe", ImagePath = _ => (true, @"D:\Somewhere Else\SessionInsights.Web.exe") };

        fake.Read().ShouldBe(ListenerState.Installed);
        Environment.ProcessPath.ShouldNotBe(@"D:\Somewhere Else\SessionInsights.Open.exe");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void An_own_image_path_that_cannot_be_read_is_other(string? own)
    {
        new Fake { Own = () => own }.Read().ShouldBe(ListenerState.Other);
    }

    [Fact]
    public void An_own_image_path_call_that_throws_is_other()
    {
        new Fake { Own = () => throw new InvalidOperationException("no path") }.Read().ShouldBe(ListenerState.Other);
    }

    [Fact]
    public void The_grow_race_is_other_never_none_and_is_not_retried()
    {
        var fake = new Fake { SecondResult = Native.ErrorInsufficientBuffer, Table = TableBuilder.Build() };

        fake.Read().ShouldBe(ListenerState.Other);
        fake.TableCalls.ShouldBe(2);
    }

    [Theory]
    [InlineData(5u)]
    [InlineData(87u)]
    [InlineData(1u)]
    public void Any_other_failure_of_the_second_call_is_other(uint error)
    {
        var fake = new Fake { SecondResult = error, Table = TableBuilder.Build() };

        fake.Read().ShouldBe(ListenerState.Other);
        fake.TableCalls.ShouldBe(2);
    }

    [Fact]
    public void An_unexpected_result_of_the_size_call_is_other()
    {
        var fake = new Fake { FirstResult = 5, Table = TableBuilder.Build() };

        fake.Read().ShouldBe(ListenerState.Other);
    }

    [Fact]
    public void A_table_call_that_throws_is_other()
    {
        new Fake { TableThrows = true }.Read().ShouldBe(ListenerState.Other);
    }

    [Fact]
    public void A_table_that_is_larger_than_its_buffer_is_other()
    {
        new Fake { Table = TableBuilder.Build(9, TableBuilder.ListenOnLoopback(Port, ServerProcess)) }.Read().ShouldBe(ListenerState.Other);
    }

    [Fact]
    public void The_second_call_gets_a_buffer_at_least_as_large_as_the_size_it_was_told()
    {
        var fake = new Fake();

        fake.Read();

        fake.TableCalls.ShouldBe(2);
        fake.BufferLengthSecond.ShouldBeGreaterThanOrEqualTo(fake.SizeAskedFirst);
    }
}
