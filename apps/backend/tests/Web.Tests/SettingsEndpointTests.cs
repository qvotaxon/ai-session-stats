using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using SessionInsights.Application.Common;
using SessionInsights.Application.Notifications;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Security;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

public sealed class SettingsHostFactory : IsolatedHostFactory;

/// <summary>
/// The settings API with the global notifications switch. Every test sets the state it needs first, because the host (and its data
/// folder, under a temp root) is shared by the tests of this class.
/// </summary>
[Collection("IsolatedHost")]
public sealed class SettingsEndpointTests(SettingsHostFactory factory) : IClassFixture<SettingsHostFactory>
{
    private const string SettingsPath = "/api/v1/settings";
    private const string PendingPath = "/api/v1/notifications/pending";

    private static async Task<HttpClient> AuthorizedClient(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host)
    {
        var client = host.CreateClient();
        await host.Services.GetRequiredService<ApplicationReadiness>().WaitAsync(TestContext.Current.CancellationToken);
        client.DefaultRequestHeaders.Add("X-Session-Insights-Token", host.Services.GetRequiredService<IApiTokenProvider>().Token);
        return client;
    }

    private static async Task<HttpResponseMessage> Put(HttpClient client, string json) =>
        await client.PutAsync(SettingsPath, new StringContent(json, Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);

    private static async Task<(string Terminal, bool Enabled)> Read(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return (document.RootElement.GetProperty("terminal").GetString()!, document.RootElement.GetProperty("notifications").GetProperty("enabled").GetBoolean());
    }

    private static async Task<(string Terminal, bool Enabled)> Get(HttpClient client) =>
        await Read(await client.GetAsync(SettingsPath, TestContext.Current.CancellationToken));

    [Theory]
    [InlineData("GET")]
    [InlineData("PUT")]
    public async Task Without_the_token_the_settings_endpoint_is_unauthorized(string method)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), SettingsPath);
        if (method == "PUT")
        {
            request.Content = new StringContent("""{"notificationsEnabled":true}""", Encoding.UTF8, "application/json");
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task With_the_token_the_settings_read_and_write_are_ok_and_carry_the_switch()
    {
        using var client = await AuthorizedClient(factory);

        using var write = await Put(client, """{"notificationsEnabled":true}""");
        (await Read(write)).Enabled.ShouldBeTrue();

        (await Get(client)).Enabled.ShouldBeTrue();
    }

    [Fact]
    public async Task A_put_with_only_the_switch_does_not_change_or_fail_on_the_terminal()
    {
        using var client = await AuthorizedClient(factory);
        using var seed = await Put(client, """{"terminal":"cmd","notificationsEnabled":false}""");
        (await Read(seed)).ShouldBe(("cmd", false));

        using var response = await Put(client, """{"notificationsEnabled":true}""");

        (await Read(response)).ShouldBe(("cmd", true));
        (await Get(client)).ShouldBe(("cmd", true));
    }

    [Fact]
    public async Task A_put_with_only_the_terminal_does_not_change_the_switch()
    {
        using var client = await AuthorizedClient(factory);
        using var seed = await Put(client, """{"terminal":"cmd","notificationsEnabled":true}""");
        (await Read(seed)).ShouldBe(("cmd", true));

        using var response = await Put(client, """{"terminal":"pwsh"}""");

        (await Read(response)).ShouldBe(("pwsh", true));
        (await Get(client)).ShouldBe(("pwsh", true));
    }

    [Fact]
    public async Task A_put_with_both_fields_sets_both()
    {
        using var client = await AuthorizedClient(factory);

        using var response = await Put(client, """{"terminal":"cmd","notificationsEnabled":true}""");

        (await Read(response)).ShouldBe(("cmd", true));
        using var off = await Put(client, """{"terminal":"pwsh","notificationsEnabled":false}""");
        (await Read(off)).ShouldBe(("pwsh", false));
    }

    [Fact]
    public async Task A_put_with_the_switch_and_an_unsupported_terminal_is_rejected_and_changes_neither()
    {
        using var client = await AuthorizedClient(factory);
        using var seed = await Put(client, """{"terminal":"cmd","notificationsEnabled":false}""");
        (await Read(seed)).ShouldBe(("cmd", false));

        using var response = await Put(client, """{"terminal":"calc.exe","notificationsEnabled":true}""");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await Get(client)).ShouldBe(("cmd", false));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"terminal":null,"notificationsEnabled":null}""")]
    public async Task A_put_with_neither_field_behaves_as_before_a_bad_request_and_the_terminal_is_kept(string json)
    {
        using var client = await AuthorizedClient(factory);
        using var seed = await Put(client, """{"terminal":"cmd"}""");
        seed.StatusCode.ShouldBe(HttpStatusCode.OK);

        using var response = await Put(client, json);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var after = await client.GetAsync(SettingsPath, TestContext.Current.CancellationToken);
        using var document = JsonDocument.Parse(await after.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        document.RootElement.GetProperty("terminal").GetString().ShouldBe("cmd");
    }

    [Fact]
    public async Task A_put_with_neither_field_leaves_the_switch_alone()
    {
        using var client = await AuthorizedClient(factory);
        using var seed = await Put(client, """{"terminal":"cmd","notificationsEnabled":true}""");
        (await Read(seed)).ShouldBe(("cmd", true));

        using var response = await Put(client, "{}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await Get(client)).ShouldBe(("cmd", true));
    }

    [Fact]
    public async Task The_pending_endpoint_reports_enabled_and_consults_the_source_only_after_the_switch_is_turned_on()
    {
        var source = new CountingSource(new NotificationIncident(
            Guid.NewGuid(), NotificationKind.SessionWaiting, "project", SessionSource.Claude, NotificationPage.Sessions));
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<INotificationIncidentSource>(source)));
        using var client = await AuthorizedClient(host);
        using var off = await Put(client, """{"notificationsEnabled":false}""");
        (await Read(off)).Enabled.ShouldBeFalse();

        var before = await client.GetStringAsync(PendingPath, TestContext.Current.CancellationToken);
        before.ShouldBe("""{"enabled":false,"incidents":[]}""");
        source.Calls.ShouldBe(0);

        using var on = await Put(client, """{"notificationsEnabled":true}""");
        (await Read(on)).Enabled.ShouldBeTrue();

        using var document = JsonDocument.Parse(await client.GetStringAsync(PendingPath, TestContext.Current.CancellationToken));
        document.RootElement.GetProperty("enabled").GetBoolean().ShouldBeTrue();
        document.RootElement.GetProperty("incidents").GetArrayLength().ShouldBe(1);
        source.Calls.ShouldBe(1);
    }

    private sealed class CountingSource(params NotificationIncident[] incidents) : INotificationIncidentSource
    {
        private int calls;

        public int Calls => Volatile.Read(ref calls);

        public ValueTask<IReadOnlyList<NotificationIncident>> GetPendingAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref calls);
            return ValueTask.FromResult<IReadOnlyList<NotificationIncident>>(incidents);
        }
    }
}
