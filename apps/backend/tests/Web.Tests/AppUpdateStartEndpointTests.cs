using System;
using System.Linq;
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
public sealed class AppUpdateStartEndpointTests(SecurityFixture factory)
{
    private const string Tag = "v1.2.4";
    private const string RunRefusal = "A report or Evolve run is still running. Update when it has finished.";

    private sealed record Harness(WebApplicationFactory<Program> App, IProcessRunner Runner, IReportActivity Reports, ISkillAnalysisActivity Evolve);

    private Harness Create(bool installed = true, string latestTag = Tag, bool available = true)
    {
        var updates = Substitute.For<IAppUpdates>();
        updates.Current.Returns(new AppUpdateStatus("1.2.3", latestTag[1..], latestTag, available, AppUpdateErrors.None, DateTimeOffset.UnixEpoch));
        var layout = Substitute.For<IInstallLayout>();
        layout.IsInstalled.Returns(installed);
        layout.AppPath.Returns(@"C:\Test\SessionInsights\app");
        var runner = Substitute.For<IProcessRunner>();
        runner.RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>()).Returns(new ProcessResult(0, "", ""));
        var reports = Substitute.For<IReportActivity>();
        var evolve = Substitute.For<ISkillAnalysisActivity>();
        var app = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddSingleton(updates);
            services.AddSingleton(layout);
            services.AddSingleton(runner);
            services.AddSingleton(reports);
            services.AddSingleton(evolve);
            // An installed layout starts the real checker at startup: keep it away from GitHub.
            services.ConfigureAll<HttpClientFactoryOptions>(o => o.HttpMessageHandlerBuilderActions.Add(b => b.PrimaryHandler = new CountingHandler()));
        }));
        return new Harness(app, runner, reports, evolve);
    }

    private HttpRequestMessage Post(object? body, bool token = true, string? host = null, string? origin = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/app/update") { Content = JsonContent.Create(body) };
        if (token) { request.Headers.Add("X-Session-Insights-Token", factory.Token); }
        if (host is not null) { request.Headers.Host = host; }
        if (origin is not null) { request.Headers.Add("Origin", origin); }
        return request;
    }

    // The host also runs CLI detection through the same runner at startup; only the start script counts here.
    private static ProcessSpec[] StartScriptSpecs(IProcessRunner runner) =>
        runner.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(IProcessRunner.RunAsync))
            .Select(c => (ProcessSpec)c.GetArguments()[0]!)
            .Where(s => s.Arguments.Any(a => a.EndsWith("start-update.ps1", StringComparison.Ordinal)))
            .ToArray();

    private static int StartScriptCalls(IProcessRunner runner) => StartScriptSpecs(runner).Length;

    private static async Task<string?> Detail(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("detail").GetString();

    [Fact]
    public async Task Starting_an_update_needs_the_api_token()
    {
        var h = Create();
        using var app = h.App;
        using var client = await app.CreateReadyClientAsync(TestContext.Current.CancellationToken);

        using var response = await client.SendAsync(Post(new { tag = Tag }, token: false), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        StartScriptCalls(h.Runner).ShouldBe(0);
    }

    [Theory]
    [InlineData("evil.example", null)]
    [InlineData(null, "https://evil.example")]
    [InlineData(null, "null")]
    public async Task A_wrong_host_or_a_foreign_origin_gets_403_even_with_the_token(string? host, string? origin)
    {
        var h = Create();
        using var app = h.App;
        using var client = await app.CreateReadyClientAsync(TestContext.Current.CancellationToken);

        using var response = await client.SendAsync(Post(new { tag = Tag }, host: host, origin: origin), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        StartScriptCalls(h.Runner).ShouldBe(0);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"tag\":null}")]
    [InlineData("{\"tag\":\"1.2.4\"}")]
    [InlineData("{\"tag\":\"v1.2.4-preview\"}")]
    [InlineData("{\"tag\":\"v1.2.4; calc\"}")]
    [InlineData("{\"tag\":\"v1.2.4\\n\"}")]
    [InlineData("{\"tag\":\"v\u0663.\u0663.\u0663\"}")]
    [InlineData("{\"tag\":\"v1.2.3000000000\"}")]
    public async Task A_tag_that_is_not_a_stable_release_tag_gets_400(string json)
    {
        var h = Create();
        using var app = h.App;
        using var client = await app.CreateReadyClientAsync(TestContext.Current.CancellationToken);
        using var request = Post(null);
        request.Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        StartScriptCalls(h.Runner).ShouldBe(0);
    }

    [Fact]
    public async Task A_source_install_gets_409_with_the_install_a_release_build_text()
    {
        var h = Create(installed: false);
        using var app = h.App;
        using var client = await app.CreateReadyClientAsync(TestContext.Current.CancellationToken);

        using var response = await client.SendAsync(Post(new { tag = Tag }), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await Detail(response)).ShouldBe("This installation cannot update itself. Install a release build first.");
    }

    [Theory]
    [InlineData("v9.9.9", true)]
    [InlineData(Tag, false)]
    public async Task A_tag_other_than_the_available_one_or_nothing_available_gets_409(string requested, bool available)
    {
        var h = Create(available: available);
        using var app = h.App;
        using var client = await app.CreateReadyClientAsync(TestContext.Current.CancellationToken);

        using var response = await client.SendAsync(Post(new { tag = requested }), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await Detail(response)).ShouldBe("The available update changed. Check again.");
    }

    [Fact]
    public async Task An_active_report_run_gets_409_and_nothing_starts()
    {
        var h = Create();
        h.Reports.HasActiveRun.Returns(true);
        using var app = h.App;
        using var client = await app.CreateReadyClientAsync(TestContext.Current.CancellationToken);

        using var response = await client.SendAsync(Post(new { tag = Tag }), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await Detail(response)).ShouldBe(RunRefusal);
        StartScriptCalls(h.Runner).ShouldBe(0);
    }

    [Fact]
    public async Task An_active_evolve_run_gets_409_and_nothing_starts()
    {
        var h = Create();
        h.Evolve.HasActiveAnalysis.Returns(true);
        using var app = h.App;
        using var client = await app.CreateReadyClientAsync(TestContext.Current.CancellationToken);

        using var response = await client.SendAsync(Post(new { tag = Tag }), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await Detail(response)).ShouldBe(RunRefusal);
        StartScriptCalls(h.Runner).ShouldBe(0);
    }

    [Fact]
    public async Task An_accepted_start_gets_202_runs_the_script_once_and_a_second_start_gets_409()
    {
        var h = Create();
        using var app = h.App;
        using var client = await app.CreateReadyClientAsync(TestContext.Current.CancellationToken);

        using var first = await client.SendAsync(Post(new { tag = Tag }), TestContext.Current.CancellationToken);
        using var second = await client.SendAsync(Post(new { tag = Tag }), TestContext.Current.CancellationToken);

        first.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        second.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await Detail(second)).ShouldBe("An update is already starting.");
        var arguments = StartScriptSpecs(h.Runner).Single().Arguments.ToList();
        arguments[arguments.IndexOf("-ExpectedTag") + 1].ShouldBe(Tag);
        StartScriptCalls(h.Runner).ShouldBe(1);
    }

    [Fact]
    public async Task While_the_update_is_starting_new_report_and_evolve_runs_are_refused()
    {
        var h = Create();
        using var app = h.App;
        using var client = await app.CreateReadyClientAsync(TestContext.Current.CancellationToken);
        using var accepted = await client.SendAsync(Post(new { tag = Tag }), TestContext.Current.CancellationToken);
        accepted.StatusCode.ShouldBe(HttpStatusCode.Accepted);

        using var report = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sessions/3f2504e0-4f89-11d3-9a0c-0305e82c3301/reports");
        report.Headers.Add("X-Session-Insights-Token", factory.Token);
        using var response = await client.SendAsync(report, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        problem.GetProperty("detail").GetString().ShouldBe(UpdateStartGateMessages.Refusal);
        problem.GetProperty("code").GetString().ShouldBe("update_starting");
    }

    [Fact]
    public async Task A_failed_script_gets_the_fixed_text_and_the_gate_is_open_again()
    {
        var h = Create();
        h.Runner.RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>()).Returns(new ProcessResult(4, "", ""));
        using var app = h.App;
        using var client = await app.CreateReadyClientAsync(TestContext.Current.CancellationToken);

        using var failed = await client.SendAsync(Post(new { tag = Tag }), TestContext.Current.CancellationToken);
        h.Runner.RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<CancellationToken>()).Returns(new ProcessResult(0, "", ""));
        using var retried = await client.SendAsync(Post(new { tag = Tag }), TestContext.Current.CancellationToken);

        failed.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await Detail(failed)).ShouldBe("Could not start the update (Task Scheduler refused it). Nothing was changed.");
        retried.StatusCode.ShouldBe(HttpStatusCode.Accepted);
    }
}
