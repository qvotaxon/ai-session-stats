using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using NSubstitute;
using SessionInsights.Application.Common;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

[Collection("Security")]
public sealed class AppUpdateEndpointTests(SecurityFixture factory)
{
    private static readonly DateTimeOffset CheckedAt = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private static AppUpdateStatus Status(string error = AppUpdateErrors.None) =>
        new("1.2.3", "1.2.4", "v1.2.4", true, error, CheckedAt);

    private WebApplicationFactory<Program> WithUpdates(IAppUpdates updates, bool installed)
    {
        var layout = Substitute.For<IInstallLayout>();
        layout.IsInstalled.Returns(installed);
        return factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddSingleton(updates);
            services.AddSingleton(layout);
        }));
    }

    private HttpRequestMessage Request(HttpMethod method, string url, bool withToken = true)
    {
        var request = new HttpRequestMessage(method, url);
        if (withToken)
        {
            request.Headers.Add("X-Session-Insights-Token", factory.Token);
        }

        return request;
    }

    [Theory]
    [InlineData("GET", "/api/v1/app/update")]
    [InlineData("POST", "/api/v1/app/update/check")]
    public async Task The_update_endpoints_require_the_api_token(string method, string url)
    {
        using var client = factory.CreateClient();
        using var response = await client.SendAsync(Request(new HttpMethod(method), url, withToken: false), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task On_a_source_install_the_state_shows_the_installed_version_and_cannot_update()
    {
        using var client = factory.CreateClient();
        using var response = await client.SendAsync(Request(HttpMethod.Get, "/api/v1/app/update"), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        body.GetProperty("currentVersion").GetString().ShouldBe(factory.Services.GetRequiredService<IInstalledVersion>().Value);
        body.GetProperty("error").GetString().ShouldBe(AppUpdateErrors.SourceInstall);
        body.GetProperty("canUpdate").GetBoolean().ShouldBeFalse();
        body.GetProperty("available").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task On_an_installed_copy_the_state_is_the_servers_last_result_and_can_update()
    {
        var updates = Substitute.For<IAppUpdates>();
        updates.Current.Returns(Status());
        using var app = WithUpdates(updates, installed: true);
        using var client = await app.CreateReadyClientAsync(TestContext.Current.CancellationToken);

        using var response = await client.SendAsync(Request(HttpMethod.Get, "/api/v1/app/update"), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        body.GetProperty("currentVersion").GetString().ShouldBe("1.2.3");
        body.GetProperty("latestVersion").GetString().ShouldBe("1.2.4");
        body.GetProperty("latestTag").GetString().ShouldBe("v1.2.4");
        body.GetProperty("available").GetBoolean().ShouldBeTrue();
        body.GetProperty("error").GetString().ShouldBe(AppUpdateErrors.None);
        body.GetProperty("checkedAt").GetDateTimeOffset().ShouldBe(CheckedAt);
        body.GetProperty("canUpdate").GetBoolean().ShouldBeTrue();
        await updates.DidNotReceive().CheckNowAsync(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_live_check_runs_through_check_now_and_says_whether_it_was_fresh(bool fresh)
    {
        var updates = Substitute.For<IAppUpdates>();
        updates.CheckNowAsync(Arg.Any<CancellationToken>()).Returns(new AppUpdateCheckResult(Status(AppUpdateErrors.RateLimited), fresh));
        using var app = WithUpdates(updates, installed: true);
        using var client = await app.CreateReadyClientAsync(TestContext.Current.CancellationToken);

        using var response = await client.SendAsync(Request(HttpMethod.Post, "/api/v1/app/update/check"), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        body.GetProperty("fresh").GetBoolean().ShouldBe(fresh);
        body.GetProperty("error").GetString().ShouldBe(AppUpdateErrors.RateLimited);
        body.GetProperty("checkedAt").GetDateTimeOffset().ShouldBe(CheckedAt);
        body.GetProperty("canUpdate").GetBoolean().ShouldBeTrue();
        await updates.Received(1).CheckNowAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_live_check_on_a_source_install_makes_no_request_and_is_not_fresh()
    {
        using var client = factory.CreateClient();
        using var response = await client.SendAsync(Request(HttpMethod.Post, "/api/v1/app/update/check"), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        body.GetProperty("fresh").GetBoolean().ShouldBeFalse();
        body.GetProperty("error").GetString().ShouldBe(AppUpdateErrors.SourceInstall);
        body.GetProperty("canUpdate").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task The_test_host_makes_no_outbound_request_when_it_starts_or_is_asked_for_the_update_state()
    {
        var outbound = new CountingHandler();
        using var app = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.ConfigureAll<HttpClientFactoryOptions>(o => o.HttpMessageHandlerBuilderActions.Add(b => b.PrimaryHandler = outbound))));
        using var client = app.CreateClient();
        await app.Services.GetRequiredService<ApplicationReadiness>().WaitAsync(TestContext.Current.CancellationToken);

        using var state = await client.SendAsync(Request(HttpMethod.Get, "/api/v1/app/update"), TestContext.Current.CancellationToken);
        using var check = await client.SendAsync(Request(HttpMethod.Post, "/api/v1/app/update/check"), TestContext.Current.CancellationToken);
        await Task.Delay(300, TestContext.Current.CancellationToken);

        state.StatusCode.ShouldBe(HttpStatusCode.OK);
        check.StatusCode.ShouldBe(HttpStatusCode.OK);
        outbound.Requests.ShouldBe(0);
    }

    [Fact]
    public async Task The_outbound_counter_does_see_the_check_of_an_installed_copy()
    {
        // Proves the previous test can fail: with an installed layout the server asks GitHub at startup.
        var outbound = new CountingHandler();
        var layout = Substitute.For<IInstallLayout>();
        layout.IsInstalled.Returns(true);
        using var app = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddSingleton(layout);
            services.ConfigureAll<HttpClientFactoryOptions>(o => o.HttpMessageHandlerBuilderActions.Add(b => b.PrimaryHandler = outbound));
        }));
        using var client = app.CreateClient();

        await outbound.WaitForRequestAsync(TestContext.Current.CancellationToken);

        outbound.Requests.ShouldBeGreaterThanOrEqualTo(1);
    }
}

/// <summary>Counts outbound requests of the host under test and fails every one of them.</summary>
internal sealed class CountingHandler : HttpMessageHandler
{
    private readonly SemaphoreSlim seen = new(0);
    private int requests;

    public int Requests => Volatile.Read(ref requests);

    public async Task WaitForRequestAsync(CancellationToken cancellationToken) =>
        (await seen.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken)).ShouldBeTrue("no outbound request arrived");

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref requests);
        seen.Release();
        throw new HttpRequestException("blocked by the test");
    }
}
