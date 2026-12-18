using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc.Testing;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

public sealed class KestrelHostFactory : IsolatedHostFactory, IAsyncLifetime
{
    // The app's own Listen(IPAddress.Loopback, port) is kept: no port is passed here, so the socket under test is the server's.
    public KestrelHostFactory() => UseKestrel();

    public ValueTask InitializeAsync()
    {
        StartServer();
        return ValueTask.CompletedTask;
    }
}

/// <summary>Against the real server socket, a second socket of the same user cannot bind the server's port.</summary>
[Collection("IsolatedHost")]
public sealed class KestrelBindTests(KestrelHostFactory factory) : IClassFixture<KestrelHostFactory>
{
    [Fact]
    public async Task The_server_listens_on_the_configured_loopback_port()
    {
        using var http = new HttpClient();
        using var response = await http.GetAsync($"http://127.0.0.1:{factory.Port}/health", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_second_socket_cannot_bind_the_servers_port(bool reuseAddress)
    {
        using var warmUp = new HttpClient();
        using var health = await warmUp.GetAsync($"http://127.0.0.1:{factory.Port}/health", TestContext.Current.CancellationToken);
        health.StatusCode.ShouldBe(HttpStatusCode.OK);

        using var second = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        if (reuseAddress)
        {
            second.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        }

        Should.Throw<SocketException>(() => second.Bind(new IPEndPoint(IPAddress.Loopback, factory.Port)));
    }

    [Fact]
    public async Task The_host_stays_inside_the_temp_root()
    {
        using var http = new HttpClient();
        using var response = await http.GetAsync($"http://127.0.0.1:{factory.Port}/", TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        factory.AssertConfinedToTempRoot();
    }
}
