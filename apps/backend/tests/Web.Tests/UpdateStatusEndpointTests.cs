using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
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

/// <summary>The two anonymous loopback endpoints the tray uses (ADR-0024): outside /api, so the Host and Origin checks apply.</summary>
[Collection("Security")]
public sealed class UpdateStatusEndpointTests(SecurityFixture factory)
{
    private const string ClientHeader = "X-Session-Insights-Client";
    private static readonly DateTimeOffset CheckedAt = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private static readonly string[] GetFields = ["available", "currentVersion", "error", "latestTag", "latestVersion"];
    private static readonly string[] PostFields = [.. GetFields, "fresh"];

    static UpdateStatusEndpointTests() => Array.Sort(PostFields, StringComparer.Ordinal);

    private static AppUpdateStatus Status() => new("1.2.3", "1.2.4", "v1.2.4", true, AppUpdateErrors.None, CheckedAt);

    private (WebApplicationFactory<Program> App, IAppUpdates Updates) Stubbed()
    {
        var updates = Substitute.For<IAppUpdates>();
        updates.Current.Returns(Status());
        updates.CheckNowAsync(Arg.Any<CancellationToken>()).Returns(new AppUpdateCheckResult(Status(), Fresh: true));
        return (factory.WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton(updates))), updates);
    }

    private static HttpRequestMessage Request(HttpMethod method, string url = "/update-status", string? host = null, string? origin = null, bool client = false, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = content };
        if (host is not null) { request.Headers.Host = host; }
        if (origin is not null) { request.Headers.Add("Origin", origin); }
        if (client) { request.Headers.Add(ClientHeader, "tray"); }
        return request;
    }

    private static string[] Fields(JsonElement body) => [.. body.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)];

    [Fact]
    public async Task The_get_is_anonymous_returns_only_the_allowed_fields_and_is_not_cached()
    {
        var (app, updates) = Stubbed();
        using var _ = app;
        using var client = app.CreateClient();

        using var response = await client.SendAsync(Request(HttpMethod.Get), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).RootElement;
        Fields(body).ShouldBe(GetFields);
        body.GetProperty("currentVersion").GetString().ShouldBe("1.2.3");
        body.GetProperty("latestVersion").GetString().ShouldBe("1.2.4");
        body.GetProperty("latestTag").GetString().ShouldBe("v1.2.4");
        body.GetProperty("available").GetBoolean().ShouldBeTrue();
        body.GetProperty("error").GetString().ShouldBe(AppUpdateErrors.None);
    }

    [Fact]
    public async Task The_get_has_no_side_effects()
    {
        var (app, updates) = Stubbed();
        using var _ = app;
        using var client = app.CreateClient();

        using var response = await client.SendAsync(Request(HttpMethod.Get), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        await updates.DidNotReceive().CheckNowAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_post_with_the_client_header_runs_a_check_and_returns_only_the_allowed_fields_and_fresh()
    {
        var (app, updates) = Stubbed();
        using var _ = app;
        using var client = app.CreateClient();

        using var response = await client.SendAsync(Request(HttpMethod.Post, "/update-status/check", client: true), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).RootElement;
        Fields(body).ShouldBe(PostFields);
        body.GetProperty("fresh").GetBoolean().ShouldBeTrue();
        body.GetProperty("available").GetBoolean().ShouldBeTrue();
        await updates.Received(1).CheckNowAsync(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("http://localhost:1")]
    [InlineData("http://127.0.0.1:5180")]
    public async Task The_post_without_the_client_header_is_refused_with_400_also_from_a_page_on_another_loopback_port(string? origin)
    {
        var (app, updates) = Stubbed();
        using var _ = app;
        using var client = app.CreateClient();

        using var response = await client.SendAsync(Request(HttpMethod.Post, "/update-status/check", origin: origin), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        await updates.DidNotReceive().CheckNowAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_post_with_another_value_of_the_client_header_is_refused_with_400()
    {
        var (app, updates) = Stubbed();
        using var _ = app;
        using var client = app.CreateClient();
        using var request = Request(HttpMethod.Post, "/update-status/check");
        request.Headers.Add(ClientHeader, "browser");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        await updates.DidNotReceive().CheckNowAsync(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("GET", "/update-status")]
    [InlineData("POST", "/update-status/check")]
    public async Task A_wrong_host_a_foreign_origin_and_a_null_origin_get_403(string method, string url)
    {
        var (app, updates) = Stubbed();
        using var _ = app;
        using var client = app.CreateClient();
        var verb = new HttpMethod(method);

        foreach (var (host, origin) in new (string?, string?)[] { ("evil.example", null), (null, "https://evil.example"), (null, "null") })
        {
            using var response = await client.SendAsync(Request(verb, url, host, origin, client: true), TestContext.Current.CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, $"{method} host={host} origin={origin}");
        }

        await updates.DidNotReceive().CheckNowAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_post_accepts_a_missing_or_zero_content_length_and_needs_no_content_type()
    {
        var (app, _) = Stubbed();
        using var _app = app;
        using var client = app.CreateClient();

        using var noContent = await client.SendAsync(Request(HttpMethod.Post, "/update-status/check", client: true), TestContext.Current.CancellationToken);
        using var emptyContent = await client.SendAsync(
            Request(HttpMethod.Post, "/update-status/check", client: true, content: new ByteArrayContent([])), TestContext.Current.CancellationToken);

        noContent.StatusCode.ShouldBe(HttpStatusCode.OK);
        emptyContent.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_post_refuses_a_body()
    {
        var (app, updates) = Stubbed();
        using var _ = app;
        using var client = app.CreateClient();

        using var response = await client.SendAsync(
            Request(HttpMethod.Post, "/update-status/check", client: true, content: new StringContent("{}", Encoding.UTF8, "application/json")),
            TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        await updates.DidNotReceive().CheckNowAsync(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("/update-status")]
    [InlineData("/update-status/check")]
    public async Task A_preflight_gets_no_cors_headers(string url)
    {
        using var client = factory.CreateClient();
        using var request = Request(new HttpMethod("OPTIONS"), url, origin: "http://localhost:1");
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", ClientHeader.ToLowerInvariant());

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.Headers.Concat(response.Content.Headers).Select(h => h.Key)
            .ShouldNotContain(name => name.StartsWith("Access-Control-", StringComparison.OrdinalIgnoreCase));
        response.IsSuccessStatusCode.ShouldBeFalse();
    }

    [Fact]
    public async Task On_a_source_install_both_endpoints_answer_without_a_github_request()
    {
        var outbound = new CountingHandler();
        using var app = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.ConfigureAll<HttpClientFactoryOptions>(o => o.HttpMessageHandlerBuilderActions.Add(b => b.PrimaryHandler = outbound))));
        using var client = app.CreateClient();

        using var get = await client.SendAsync(Request(HttpMethod.Get), TestContext.Current.CancellationToken);
        using var post = await client.SendAsync(Request(HttpMethod.Post, "/update-status/check", client: true), TestContext.Current.CancellationToken);

        var body = JsonDocument.Parse(await post.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).RootElement;
        body.GetProperty("error").GetString().ShouldBe(AppUpdateErrors.SourceInstall);
        body.GetProperty("fresh").GetBoolean().ShouldBeFalse();
        (await get.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain(AppUpdateErrors.SourceInstall);
        outbound.Requests.ShouldBe(0);
    }

    [Fact]
    public async Task The_post_makes_no_github_call_within_the_interval_of_the_startup_check()
    {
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
        await Task.Delay(300, TestContext.Current.CancellationToken);

        for (var i = 0; i < 3; i++)
        {
            using var response = await client.SendAsync(Request(HttpMethod.Post, "/update-status/check", client: true), TestContext.Current.CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).RootElement;
            body.GetProperty("fresh").GetBoolean().ShouldBeFalse();
        }

        outbound.Requests.ShouldBe(1);
    }
}
