using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SessionInsights.Application.Logs;
using SessionInsights.Application.Common;
using SessionInsights.Web.Middleware;
using Shouldly;
using SessionInsights.Infrastructure.Security;
using Xunit;

namespace SessionInsights.Web.Tests;

public sealed class SecurityFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    private static readonly string[] SettingNames =
    [
        "SessionInsights__DataRoot",
        "SessionInsights__CopilotRoot",
        "SessionInsights__ClaudeRoot",
        "SessionInsights__ClaudeConfigDir",
        "SessionInsights__CopilotHome",
        "SessionInsights__StaticFilesPath",
    ];

    private readonly string root = Path.Combine(Path.GetTempPath(), "si-web-tests-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, string?> previous = [];

    public SecurityFixture()
    {
        // The composition root reads configuration eagerly, so point every root at an empty temp folder via the environment.
        // Environment variables are process-wide, so the previous values are put back when the fixture is disposed.
        foreach (var name in SettingNames)
        {
            previous[name] = Environment.GetEnvironmentVariable(name);
        }

        Directory.CreateDirectory(root);
        Environment.SetEnvironmentVariable("SessionInsights__DataRoot", Path.Combine(root, "data"));
        Environment.SetEnvironmentVariable("SessionInsights__CopilotRoot", Path.Combine(root, "copilot"));
        Environment.SetEnvironmentVariable("SessionInsights__ClaudeRoot", Path.Combine(root, "claude"));
        // The Claude settings file must never be the real one: nothing in a test may read or write it.
        Environment.SetEnvironmentVariable("SessionInsights__ClaudeConfigDir", Path.Combine(root, "claude-config"));
        // Without this the home comes from the profile, and the own-sessions check and the Copilot session cleanup would use the real one.
        Environment.SetEnvironmentVariable("SessionInsights__CopilotHome", Path.Combine(root, "copilot-home"));
        Environment.SetEnvironmentVariable("SessionInsights__StaticFilesPath", Path.Combine(root, "static"));
        Directory.CreateDirectory(Path.Combine(root, "copilot-home"));
        Directory.CreateDirectory(Path.Combine(root, "copilot"));
        Directory.CreateDirectory(Path.Combine(root, "claude"));
        Directory.CreateDirectory(Path.Combine(root, "static"));
        File.WriteAllText(Path.Combine(root, "static", "index.html"), "<html><head></head><body>spa</body></html>");
        File.WriteAllText(Path.Combine(root, "static", "theme-init.js"), "(function () { window.localStorage.getItem('si-theme'); })();");
    }

    public string Token => Services.GetRequiredService<IApiTokenProvider>().Token;

    public async ValueTask InitializeAsync()
    {
        using var client = CreateClient();
        await Services.GetRequiredService<ApplicationReadiness>().WaitAsync(TestContext.Current.CancellationToken);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            foreach (var (name, value) in previous)
            {
                Environment.SetEnvironmentVariable(name, value);
            }

            try
            {
                Directory.Delete(root, true);
            }
            catch (IOException)
            {
                // Best effort: the temp folder is not important.
            }
        }
    }
}

// SecurityFixture sets SessionInsights__* environment variables, which count for the whole process. A test that builds the app at the
// same time would read the folders of this fixture, so this collection never runs next to another one.
[CollectionDefinition("Security", DisableParallelization = true)]
public sealed class SecurityCollection : ICollectionFixture<SecurityFixture>
{
}

[Collection("Security")]
public sealed class SecurityMiddlewareTests(SecurityFixture factory)
{
    private HttpRequestMessage Get(string url, bool withToken = false, string? host = null, string? origin = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (withToken)
        {
            request.Headers.Add("X-Session-Insights-Token", factory.Token);
        }

        if (host is not null)
        {
            request.Headers.Host = host;
        }

        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        return request;
    }

    private async Task<HttpStatusCode> Status(HttpRequestMessage request)
    {
        using var client = factory.CreateClient();
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }

    [Fact]
    public async Task Security_headers_are_sent_on_spa_api_401_health_and_deep_links()
    {
        using var client = factory.CreateClient();
        foreach (var path in new[] { "/", "/health", "/api/v1/sessions", "/some/deep/link", "/index.html" })
        {
            using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
            var csp = response.Headers.GetValues("Content-Security-Policy").Single();
            csp.ShouldContain("default-src 'self'", customMessage: path);
            csp.ShouldContain("frame-ancestors 'none'");
            csp.ShouldContain("object-src 'none'");
            csp.ShouldContain("base-uri 'none'");
            csp.ShouldContain("form-action 'self'");
            csp.ShouldContain("style-src 'self' 'unsafe-inline'");
            csp.ShouldNotContain("script-src");
            response.Headers.GetValues("Referrer-Policy").Single().ShouldBe("no-referrer", path);
            response.Headers.GetValues("X-Content-Type-Options").Single().ShouldBe("nosniff", path);
            response.Headers.GetValues("X-Frame-Options").Single().ShouldBe("DENY", path);
        }
    }

    [Fact]
    public async Task The_theme_script_is_served_as_a_same_origin_script_and_the_csp_still_blocks_inline_scripts()
    {
        // index.html loads /theme-init.js before the app bundle, so the dark theme is set before first paint.
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/theme-init.js", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBeOneOf("text/javascript", "application/javascript");
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("si-theme");
        response.Headers.GetValues("X-Content-Type-Options").Single().ShouldBe("nosniff");
        var csp = response.Headers.GetValues("Content-Security-Policy").Single();
        csp.ShouldContain("default-src 'self'");
        csp.ShouldNotContain("script-src");
        csp.ShouldNotContain("unsafe-eval");
        csp.Split(';').Select(directive => directive.Trim()).Where(directive => !directive.StartsWith("style-src", StringComparison.Ordinal))
            .ShouldAllBe(directive => !directive.Contains("unsafe-inline", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Security_headers_are_sent_on_a_forbidden_host_response()
    {
        using var client = factory.CreateClient();
        using var request = Get("/health", host: "evil.example");
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        response.Headers.Contains("Content-Security-Policy").ShouldBeTrue();
        response.Headers.Contains("X-Frame-Options").ShouldBeTrue();
    }

    // The browser may keep an answer without this header on disk, where Clear, deleting a report and uninstalling do not reach (#931).
    [Theory]
    [InlineData("/api/v1/sessions", true, HttpStatusCode.OK)]
    [InlineData("/API/V1/Sessions", true, HttpStatusCode.OK)]
    [InlineData("/api/v1/sessions/6f9619ff-8b86-4d01-b42d-00c04fc964ff", true, HttpStatusCode.NotFound)]
    [InlineData("/api/v1/sessions/6f9619ff-8b86-4d01-b42d-00c04fc964ff/reports", true, HttpStatusCode.NotFound)]
    [InlineData("/api/v1/sessions/6f9619ff-8b86-4d01-b42d-00c04fc964ff/reports/0b0e8c6e-3f0a-4d0b-9d0e-2a6b1c1f4e11/content", true, HttpStatusCode.NotFound)]
    [InlineData("/api/v1/sessions/6f9619ff-8b86-4d01-b42d-00c04fc964ff/reports/0b0e8c6e-3f0a-4d0b-9d0e-2a6b1c1f4e11/download", true, HttpStatusCode.NotFound)]
    [InlineData("/api/v1/evolve/projects", true, HttpStatusCode.OK)]
    [InlineData("/api/v1/settings", true, HttpStatusCode.OK)]
    [InlineData("/api/v1/sessions/not-a-guid", true, HttpStatusCode.BadRequest)]
    [InlineData("/api/v1/sessions", false, HttpStatusCode.Unauthorized)]
    [InlineData("/api/v1/nope", true, HttpStatusCode.NotFound)]
    public async Task Every_api_answer_is_not_stored(string path, bool withToken, HttpStatusCode expected)
    {
        using var client = factory.CreateClient();
        using var request = Get(path, withToken);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(expected);
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
    }

    [Fact]
    public async Task A_path_that_only_starts_with_the_same_letters_as_api_keeps_its_own_cache_rule()
    {
        using var client = factory.CreateClient();
        using var response = await client.PostAsync("/apix", null, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (response.Headers.CacheControl?.NoStore ?? false).ShouldBeFalse();
    }

    [Fact]
    public async Task Health_is_anonymous() =>(await Status(Get("/health"))).ShouldBe(HttpStatusCode.OK);

    // The anonymous surface: every endpoint outside /api needs no token and still gets the Host and Origin checks.
    [Theory]
    [InlineData("/health")]
    [InlineData("/startup")]
    [InlineData("/version")]
    [InlineData("/update-status")]
    public async Task An_anonymous_endpoint_needs_no_token_but_refuses_a_wrong_host_and_a_foreign_or_null_origin(string path)
    {
        (await Status(Get(path))).ShouldBe(HttpStatusCode.OK);
        (await Status(Get(path, host: "evil.example"))).ShouldBe(HttpStatusCode.Forbidden);
        (await Status(Get(path, origin: "https://evil.example"))).ShouldBe(HttpStatusCode.Forbidden);
        (await Status(Get(path, origin: "null"))).ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Version_is_anonymous_and_returns_the_application_version()
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/version", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var expectedVersion = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion.Split('+')[0];
        body.ShouldBe($"{{\"version\":\"{expectedVersion}\"}}");
    }

    [Fact]
    public async Task Api_without_token_is_unauthorized() => (await Status(Get("/api/v1/sessions"))).ShouldBe(HttpStatusCode.Unauthorized);

    [Fact]
    public async Task Application_log_requires_a_token() =>
        (await Status(Get("/api/v1/logs"))).ShouldBe(HttpStatusCode.Unauthorized);

    [Fact]
    public async Task Application_log_contains_general_errors_and_is_not_cached()
    {
        using var client = factory.CreateClient();
        var marker = "General application failure " + Guid.NewGuid().ToString("N");
        factory.Services.GetRequiredService<ILogger<SecurityMiddlewareTests>>().LogError("{Diagnostic}", marker);
        using var request = Get("/api/v1/logs", withToken: true);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        var log = await response.Content.ReadFromJsonAsync<ApplicationLogDto>(TestContext.Current.CancellationToken);
        log.ShouldNotBeNull().Content.ShouldContain(marker);
        log.FileName.ShouldNotBeNull().ShouldStartWith("session-insights-");
    }

    [Fact]
    public async Task Api_with_wrong_token_is_unauthorized()
    {
        var request = Get("/api/v1/sessions");
        request.Headers.Add("X-Session-Insights-Token", "nope");
        (await Status(request)).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Api_with_token_returns_an_empty_page() => (await Status(Get("/api/v1/sessions", withToken: true))).ShouldBe(HttpStatusCode.OK);

    [Fact]
    public async Task Claude_allowance_is_authenticated_and_not_cached()
    {
        using var client = factory.CreateClient();
        using var request = Get("/api/v1/claude/allowance", withToken: true);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("\"status\":\"unavailable\"");
    }

    [Fact]
    public async Task Claude_status_line_check_requires_a_token() =>
        (await Status(Get("/api/v1/claude/statusline"))).ShouldBe(HttpStatusCode.Unauthorized);

    [Fact]
    public async Task Claude_status_line_check_is_not_cached_and_reports_a_source_run_as_not_installed()
    {
        using var client = factory.CreateClient();
        using var request = Get("/api/v1/claude/statusline", withToken: true);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("\"status\":\"notInstalled\"");
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    [InlineData("DELETE")]
    public async Task Claude_protection_requires_a_token_for_every_method(string method) =>
        (await Status(new HttpRequestMessage(new HttpMethod(method), "/api/v1/claude/protection"))).ShouldBe(HttpStatusCode.Unauthorized);

    [Fact]
    public async Task Claude_protection_is_unavailable_for_a_source_run_and_the_write_is_refused()
    {
        using var client = factory.CreateClient();
        using var get = Get("/api/v1/claude/protection", withToken: true);
        using var state = await client.SendAsync(get, TestContext.Current.CancellationToken);
        (await state.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("\"state\":\"unavailable\"");

        using var post = new HttpRequestMessage(HttpMethod.Post, "/api/v1/claude/protection");
        post.Headers.Add("X-Session-Insights-Token", factory.Token);
        using var response = await client.SendAsync(post, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public void The_expected_script_hash_is_the_hash_of_the_script_that_ships()
    {
        var shipped = Path.Combine(AppContext.BaseDirectory, "claude-statusline.ps1");
        var expected = factory.Services.GetRequiredService<StatusLineExpectation>().ScriptSha256;

        expected.Length.ShouldBe(64);
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(shipped)))
            .ShouldBe(expected, StringCompareShould.IgnoreCase);
    }

    [Fact]
    public async Task Foreign_host_is_forbidden() => (await Status(Get("/health", host: "evil.example"))).ShouldBe(HttpStatusCode.Forbidden);

    [Theory]
    [InlineData("127.0.0.1:5180")]
    [InlineData("127.0.0.1")]
    [InlineData("localhost:5180")]
    [InlineData("[::1]:5180")]
    public async Task Loopback_hosts_are_allowed(string host) => (await Status(Get("/health", host: host))).ShouldBe(HttpStatusCode.OK);

    [Theory]
    [InlineData("127.0.0.2:5180")]
    [InlineData("127.0.0.1.evil.example:5180")]
    [InlineData("0.0.0.0:5180")]
    public async Task Other_hosts_are_forbidden(string host) => (await Status(Get("/health", host: host))).ShouldBe(HttpStatusCode.Forbidden);

    [Fact]
    public async Task Foreign_origin_is_forbidden() =>
        (await Status(Get("/api/v1/sessions", withToken: true, origin: "https://evil.example"))).ShouldBe(HttpStatusCode.Forbidden);

    [Fact]
    public async Task Loopback_origin_is_allowed() =>
        (await Status(Get("/api/v1/sessions", withToken: true, origin: "http://localhost:5173"))).ShouldBe(HttpStatusCode.OK);

    [Fact]
    public async Task Non_guid_session_id_is_a_bad_request() =>
        (await Status(Get("/api/v1/sessions/not-a-guid", withToken: true))).ShouldBe(HttpStatusCode.BadRequest);

    [Fact]
    public async Task Unknown_session_is_not_found() =>
        (await Status(Get($"/api/v1/sessions/{Guid.NewGuid():D}", withToken: true))).ShouldBe(HttpStatusCode.NotFound);

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/some/client/route")]
    public async Task Served_index_html_never_contains_the_token(string path)
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        html.ShouldContain("spa");
        html.ShouldNotContain(factory.Token);
        html.ShouldNotContain("si-token");
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
    }

    [Fact]
    public async Task Unknown_api_routes_do_not_fall_back_to_the_spa() =>
        (await Status(Get("/api/v1/nope", withToken: true))).ShouldBe(HttpStatusCode.NotFound);

    [Fact]
    public async Task Unhandled_exception_log_does_not_include_request_controlled_values()
    {
        var logger = new RecordingLogger<ExceptionHandlingMiddleware>();
        var context = new DefaultHttpContext();
        context.Request.Method = "GET\r\nForged: entry";
        context.Request.Path = "/api/\r\nForged: entry";
        var middleware = new ExceptionHandlingMiddleware(
            ThrowTestFailure,
            logger);

        await middleware.InvokeAsync(context);

        // The message names only the exception type and the top frame; no request value is in it.
        var message = logger.Messages.ShouldHaveSingleItem();
        message.ShouldBe(
            $"Unhandled exception while processing request ({nameof(InvalidOperationException)} at {typeof(SecurityMiddlewareTests).FullName}.{nameof(ThrowTestFailure)})");
        message.ShouldNotContain("GET");
        message.ShouldNotContain("/api/");
        message.ShouldNotContain("Forged");
        message.ShouldNotContain("\r");
        message.ShouldNotContain("\n");
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static Task ThrowTestFailure(HttpContext context) => throw new InvalidOperationException("test failure");

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_unprocessable_answer_says_only_when_it_is_so_that_a_saved_copy_may_remain(bool mayRemain)
    {
        var context = new DefaultHttpContext();
        using var body = new System.IO.MemoryStream();
        context.Response.Body = body;
        var middleware = new ExceptionHandlingMiddleware(
            _ => throw new SessionInsights.Application.Common.UnprocessableException("It timed out.", mayRemain),
            new RecordingLogger<ExceptionHandlingMiddleware>());

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.ShouldBe(StatusCodes.Status422UnprocessableEntity);
        using var problem = System.Text.Json.JsonDocument.Parse(body.ToArray());
        problem.RootElement.GetProperty("detail").GetString().ShouldBe("It timed out.");
        problem.RootElement.TryGetProperty("savedCopyMayRemain", out var value).ShouldBe(mayRemain);
        if (mayRemain)
        {
            value.GetBoolean().ShouldBeTrue();
        }
    }
}
