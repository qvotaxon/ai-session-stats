using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Shouldly;
using Xunit;

namespace SessionInsights.Open.Tests;

// The health probe against a one-shot stand-in listener on the loopback address (port 0, so nothing fixed is bound).
public sealed class HealthProbeTests
{
    private static async Task<(bool Result, string RequestLine)> ProbeAgainstAsync(string statusLine)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var served = Task.Run(async () =>
            {
                using var client = await listener.AcceptTcpClientAsync();
                var stream = client.GetStream();
                var buffer = new byte[4096];
                var read = await stream.ReadAsync(buffer);
                var requestLine = Encoding.ASCII.GetString(buffer, 0, read).Split("\r\n")[0];
                var reply = Encoding.ASCII.GetBytes($"HTTP/1.1 {statusLine}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(reply);
                await stream.FlushAsync();
                return requestLine;
            });

            var result = await Task.Run(() => ClickHost.Probe(new Uri($"http://127.0.0.1:{port}/health")));
            return (result, await served);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task A_200_answer_is_healthy_and_the_request_is_a_get_of_the_health_path()
    {
        var (result, requestLine) = await ProbeAgainstAsync("200 OK");

        result.ShouldBeTrue();
        requestLine.ShouldBe("GET /health HTTP/1.1");
    }

    [Theory]
    [InlineData("503 Service Unavailable")]
    [InlineData("204 No Content")]
    [InlineData("302 Found")]
    public async Task Any_other_answer_is_not_healthy_and_a_redirect_is_not_followed(string statusLine)
    {
        var (result, _) = await ProbeAgainstAsync(statusLine);

        result.ShouldBeFalse();
    }

    [Fact]
    public void A_port_nobody_listens_on_fails_the_probe()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        // The click path counts any exception from the probe as no answer (ClickPathTests).
        Should.Throw<Exception>(() => ClickHost.Probe(new Uri($"http://127.0.0.1:{port}/health")));
    }
}
