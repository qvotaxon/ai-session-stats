using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using Shouldly;
using Xunit;

namespace SessionInsights.Open.Tests;

// Pins how the click path gets its listener reader: only from ClickHost.CreateReader, which reads both address tables.
public sealed class ClickWiringTests
{
    private const string Construction = "new ListenerReader(";
    private static readonly string Source = Path.Combine(LinkRuleTests.RepositoryRoot(), "apps", "launcher", "src");

    private static string ClickHostText() => File.ReadAllText(Path.Combine(Source, "ClickHost.cs"));

    private static string Between(string text, string start, string end)
    {
        var from = text.IndexOf(start, StringComparison.Ordinal);
        var to = text.IndexOf(end, from + start.Length, StringComparison.Ordinal);
        (from >= 0 && to > from).ShouldBeTrue($"'{start}' and '{end}' were not found in order.");
        return text[from..to];
    }

    [Fact]
    public void The_launcher_builds_a_listener_reader_in_one_place_only()
    {
        var files = Directory.GetFiles(Source, "*.cs", SearchOption.AllDirectories)
            .Where(file => File.ReadAllText(file).Contains(Construction, StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToList();

        files.ShouldBe(["ClickHost.cs"]);
        ClickHostText().Split(Construction).Length.ShouldBe(2);
    }

    [Fact]
    public void The_factory_passes_the_ipv4_table_first_and_the_ipv6_table_second()
    {
        var factory = Between(ClickHostText(), "internal static ListenerReader CreateReader()", "public static int Run(");

        factory.ShouldContain("new ListenerReader(Native.GetTcpTable, Native.GetTcp6Table, Native.TryGetImagePath, Native.OwnImagePath)");
    }

    [Fact]
    public void Run_gets_its_reader_only_from_the_factory()
    {
        var run = Between(ClickHostText(), "public static int Run(", "public static string ReadRawCommandLine");

        run.Split("CreateReader()").Length.ShouldBe(2);
        run.ShouldNotContain("ListenerReader(");
        run.ShouldNotContain("Native.GetTcp");
    }

    [Fact]
    public void The_reader_the_click_path_uses_reads_a_free_port_as_none()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        ClickHost.CreateReader().Read((ushort)port).ShouldBe(ListenerState.None);
    }
}
