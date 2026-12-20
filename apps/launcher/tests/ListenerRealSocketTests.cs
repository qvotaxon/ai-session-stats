using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using Shouldly;
using Xunit;

namespace SessionInsights.Open.Tests;

// The real listener table on Windows, with sockets bound to loopback. The tests that bind the any address would raise a
// firewall prompt on a developer machine, so they run only where CI=true; the synthetic table tests cover those rows too.
public sealed class ListenerRealSocketTests
{
    private static IReadOnlyList<uint> ProcessIdsListeningOn(int port)
    {
        var size = 0;
        _ = Native.GetTcpTable(null, ref size);
        var buffer = new byte[size + 4096];
        Native.GetTcpTable(buffer, ref size).ShouldBe(Native.NoError);
        return ListenerTable.Parse(buffer, (ushort)port);
    }

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    [Fact]
    public void A_listener_on_127_0_0_1_gives_the_process_id_of_this_process()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        ProcessIdsListeningOn(port).ShouldContain((uint)Environment.ProcessId);
    }

    [Fact]
    public void A_listener_on_the_ipv6_loopback_is_not_returned()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        Assert.SkipUnless(Socket.OSSupportsIPv6, "No IPv6 on this machine.");
        using var listener = new TcpListener(IPAddress.IPv6Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        ProcessIdsListeningOn(port).ShouldBeEmpty();
    }

    [Fact]
    public void The_image_path_of_this_process_is_the_same_through_both_calls()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");

        Native.TryGetImagePath((uint)Environment.ProcessId, out var byProcessId).ShouldBeTrue();
        var own = Native.OwnImagePath();

        own.ShouldNotBeNull();
        byProcessId.ShouldBe(own, StringCompareShould.IgnoreCase);
        own.ShouldBe(Environment.ProcessPath, StringCompareShould.IgnoreCase);
    }

    [Fact]
    public void A_process_id_that_does_not_exist_has_no_readable_path()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");

        Native.TryGetImagePath(uint.MaxValue - 3, out _).ShouldBeFalse();
    }

    [Fact]
    public void A_loopback_listener_of_another_program_reads_as_other()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        new ListenerReader(Native.GetTcpTable, Native.TryGetImagePath, Native.OwnImagePath).Read((ushort)port)
            .ShouldBe(ListenerState.Other);
    }

    [Fact]
    public void A_port_nobody_listens_on_reads_as_none()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        var port = FreePort();

        new ListenerReader(Native.GetTcpTable, Native.TryGetImagePath, Native.OwnImagePath).Read((ushort)port)
            .ShouldBe(ListenerState.None);
    }

    private static ListenerState ReadBothTables(int port) =>
        new ListenerReader(Native.GetTcpTable, Native.GetTcp6Table, Native.TryGetImagePath, Native.OwnImagePath).Read((ushort)port);

    // Binding the any address raises a firewall prompt on a developer machine, so those tests run only where CI=true.
    private static void SkipUnlessCi() =>
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("CI") == "true", "Binds the any address: runs only where CI=true.");

    [Fact]
    public void A_listener_on_the_ipv6_loopback_reads_as_other()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        Assert.SkipUnless(Socket.OSSupportsIPv6, "No IPv6 on this machine.");
        using var listener = new TcpListener(IPAddress.IPv6Loopback, 0);
        listener.Start();

        ReadBothTables(((IPEndPoint)listener.LocalEndpoint).Port).ShouldBe(ListenerState.Other);
    }

    [Fact]
    public void The_reader_the_click_path_uses_reads_a_listener_on_the_ipv6_loopback_as_other()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        Assert.SkipUnless(Socket.OSSupportsIPv6, "No IPv6 on this machine.");
        using var listener = new TcpListener(IPAddress.IPv6Loopback, 0);
        listener.Start();

        ClickHost.CreateReader().Read((ushort)((IPEndPoint)listener.LocalEndpoint).Port).ShouldBe(ListenerState.Other);
    }

    [Fact]
    public void A_listener_on_the_ipv6_loopback_next_to_one_on_127_0_0_1_reads_as_other()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        Assert.SkipUnless(Socket.OSSupportsIPv6, "No IPv6 on this machine.");
        using var v4 = new TcpListener(IPAddress.Loopback, 0);
        v4.Start();
        var port = ((IPEndPoint)v4.LocalEndpoint).Port;
        using var v6 = new TcpListener(IPAddress.IPv6Loopback, port);
        v6.Start();

        ReadBothTables(port).ShouldBe(ListenerState.Other);
    }

    [Fact]
    public void A_listener_on_the_ipv4_any_address_reads_as_other()
    {
        SkipUnlessCi();
        using var listener = new TcpListener(IPAddress.Any, 0);
        listener.Start();

        ReadBothTables(((IPEndPoint)listener.LocalEndpoint).Port).ShouldBe(ListenerState.Other);
    }

    [Fact]
    public void An_ipv6_only_listener_on_the_any_address_reads_as_other()
    {
        SkipUnlessCi();
        Assert.SkipUnless(Socket.OSSupportsIPv6, "No IPv6 on this machine.");
        using var listener = new TcpListener(IPAddress.IPv6Any, 0);
        listener.Server.DualMode = false;
        listener.Start();

        ReadBothTables(((IPEndPoint)listener.LocalEndpoint).Port).ShouldBe(ListenerState.Other);
    }

    [Fact]
    public void A_dual_mode_listener_on_the_any_address_reads_as_other()
    {
        SkipUnlessCi();
        Assert.SkipUnless(Socket.OSSupportsIPv6, "No IPv6 on this machine.");
        using var listener = new TcpListener(IPAddress.IPv6Any, 0);
        listener.Server.DualMode = true;
        listener.Start();

        ReadBothTables(((IPEndPoint)listener.LocalEndpoint).Port).ShouldBe(ListenerState.Other);
    }
}
