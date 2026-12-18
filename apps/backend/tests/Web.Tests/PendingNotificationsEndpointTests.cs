using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using SessionInsights.Application.Common;
using SessionInsights.Application.Notifications;
using SessionInsights.Domain.Sessions;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

[Collection("Security")]
public sealed class PendingNotificationsEndpointTests(SecurityFixture factory)
{
    private const string Path = "/api/v1/notifications/pending";

    private static readonly HttpMethod[] WriteMethods = [HttpMethod.Post, HttpMethod.Put, HttpMethod.Delete, HttpMethod.Patch];

    private HttpRequestMessage Request(HttpMethod method, bool withToken = true, string? origin = null)
    {
        var request = new HttpRequestMessage(method, Path);
        if (withToken)
        {
            request.Headers.Add("X-Session-Insights-Token", factory.Token);
        }

        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        return request;
    }

    [Fact]
    public async Task Without_the_token_the_endpoint_is_unauthorized()
    {
        using var client = factory.CreateClient();
        using var request = Request(HttpMethod.Get, withToken: false);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task With_the_token_the_default_wiring_answers_an_empty_list_with_the_setting_off_and_is_not_cached()
    {
        using var client = factory.CreateClient();
        using var request = Request(HttpMethod.Get);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe("""{"enabled":false,"incidents":[]}""");
    }

    [Fact]
    public async Task A_foreign_origin_is_forbidden_even_with_the_token()
    {
        using var client = factory.CreateClient();
        using var request = Request(HttpMethod.Get, origin: "https://evil.example");
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_endpoint_has_no_write_verbs()
    {
        using var client = factory.CreateClient();
        var observed = new List<string>();
        foreach (var method in WriteMethods)
        {
            using var request = Request(method);
            using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

            // The server answers a non-GET on an /api path from the fallback, so a GET-only controller gives 404, not 405.
            using var reference = new HttpRequestMessage(method, "/api/v1/claude/allowance");
            reference.Headers.Add("X-Session-Insights-Token", factory.Token);
            using var referenceResponse = await client.SendAsync(reference, TestContext.Current.CancellationToken);

            if (response.StatusCode != HttpStatusCode.NotFound || response.StatusCode != referenceResponse.StatusCode)
            {
                observed.Add($"{method} -> {(int)response.StatusCode} (a GET-only controller gives {(int)referenceResponse.StatusCode})");
            }
        }

        observed.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_enabled_switch_serves_exactly_the_five_incident_properties()
    {
        var sessionId = Guid.NewGuid();
        var incident = new NotificationIncident(
            Guid.NewGuid(), NotificationKind.SessionWaiting, new string('x', 100), SessionSource.Copilot, NotificationPage.ForSession(sessionId));
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<INotificationSettings>(new FixedSettings(true));
            services.AddSingleton<INotificationIncidentSource>(new FixedSource(incident));
        }));
        using var client = host.CreateClient();
        // This host starts its own background initialisation; until it is ready every /api call gets a 503.
        await host.Services.GetRequiredService<ApplicationReadiness>().WaitAsync(TestContext.Current.CancellationToken);
        using var request = Request(HttpMethod.Get);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        document.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ShouldBe(["enabled", "incidents"]);
        var item = document.RootElement.GetProperty("incidents").EnumerateArray().ShouldHaveSingleItem();
        item.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ShouldBe(["id", "kind", "label", "page", "source"]);
        item.GetProperty("id").GetString().ShouldBe(incident.Id.ToString("D"));
        item.GetProperty("label").GetString().ShouldBe(new string('x', 64));
        item.GetProperty("page").GetString().ShouldBe("session/" + sessionId.ToString("D"));
    }

    private sealed class FixedSettings(bool enabled) : INotificationSettings
    {
        public bool Enabled => enabled;
    }

    private sealed class FixedSource(params NotificationIncident[] incidents) : INotificationIncidentSource
    {
        public ValueTask<IReadOnlyList<NotificationIncident>> GetPendingAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<NotificationIncident>>(incidents);
    }
}
