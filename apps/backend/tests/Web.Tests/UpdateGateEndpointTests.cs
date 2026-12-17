using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using SessionInsights.Application.Common;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

[Collection("Security")]
public sealed class UpdateGateEndpointTests(SecurityFixture factory)
{
    private const string SessionId = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";

    private HttpRequestMessage Post(string url, object? body = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Add("X-Session-Insights-Token", factory.Token);
        if (body is not null) { request.Content = JsonContent.Create(body); }
        return request;
    }

    [Fact]
    public async Task While_an_update_is_starting_a_report_start_and_an_evolve_analysis_get_409()
    {
        using var app = factory.WithWebHostBuilder(_ => { });
        var gate = app.Services.GetRequiredService<IUpdateStartGate>();
        using var client = await app.CreateReadyClientAsync(TestContext.Current.CancellationToken);
        gate.TryMarkStarting().ShouldBeTrue();
        try
        {
            using var report = await client.SendAsync(Post($"/api/v1/sessions/{SessionId}/reports"), TestContext.Current.CancellationToken);
            using var evolve = await client.SendAsync(
                Post("/api/v1/evolve/analysis", new { sessionId = SessionId, cli = "claude", consent = true }), TestContext.Current.CancellationToken);

            foreach (var response in new[] { report, evolve })
            {
                response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
                var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
                problem.GetProperty("detail").GetString().ShouldBe(UpdateStartGateMessages.Refusal);
                problem.GetProperty("code").GetString().ShouldBe("update_starting");
            }
        }
        finally
        {
            gate.Clear();
        }
    }

    [Fact]
    public async Task Once_the_gate_is_cleared_a_report_start_is_no_longer_refused_by_it()
    {
        using var app = factory.WithWebHostBuilder(_ => { });
        using var client = await app.CreateReadyClientAsync(TestContext.Current.CancellationToken);

        using var report = await client.SendAsync(Post($"/api/v1/sessions/{SessionId}/reports"), TestContext.Current.CancellationToken);

        // The session does not exist in the empty test host: 404, not the update refusal.
        report.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
