using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Shouldly;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Security;
using Xunit;

namespace SessionInsights.Web.Tests;

/// <summary>
/// A host whose ClaudeRoot is a real folder outside the user's profile (the system folder): the start limit of issue #511 refuses it,
/// so only the small error host runs. No switch skips the check; the folder is simply not the user's own.
/// </summary>
public sealed class ConfigurationErrorHostFactory : IsolatedHostFactory
{
    public ConfigurationErrorHostFactory() =>
        Environment.SetEnvironmentVariable("SessionInsights__ClaudeRoot", Environment.SystemDirectory); // restored by the base class
}

[Collection("IsolatedHost")]
public sealed class ConfigurationErrorHostTests(ConfigurationErrorHostFactory factory) : IClassFixture<ConfigurationErrorHostFactory>
{
    private static readonly string[] Options = ["ClaudeRoot", "CopilotRoot", "ClaudeConfigDir", "CopilotHome"];
    private static readonly string[] Reasons = ["not-fully-qualified", "not-local", "outside-profile", "other-owner", "owner-unknown"];

    [Fact]
    public async Task ConfigurationErrorHost_Startup_ReportsConfigurationErrorWithOptionAndReason()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/startup", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        json.RootElement.EnumerateObject().Select(p => p.Name).Order().ShouldBe(["refused", "status"]);
        json.RootElement.GetProperty("status").GetString().ShouldBe("configuration-error");
        var refused = json.RootElement.GetProperty("refused").EnumerateArray().ToList();
        refused.ShouldNotBeEmpty();
        foreach (var item in refused)
        {
            item.EnumerateObject().Select(p => p.Name).Order().ShouldBe(["option", "reason"]);
            Options.ShouldContain(item.GetProperty("option").GetString());
            Reasons.ShouldContain(item.GetProperty("reason").GetString());
        }

        refused.Select(i => i.GetProperty("option").GetString()).ShouldBe(["ClaudeRoot"]);
    }

    [Theory]
    [InlineData("/startup")]
    [InlineData("/health")]
    [InlineData("/")]
    [InlineData("/api/v1/sessions")]
    public async Task ConfigurationErrorHost_NoResponseContainsThePath(string path)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        var everything = response + await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        everything.ShouldNotContain(Environment.SystemDirectory, Case.Insensitive);
        everything.ShouldNotContain(Environment.SystemDirectory.Replace(@"\", @"\\"), Case.Insensitive);
        everything.ShouldNotContain(Environment.UserName, Case.Insensitive);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task ConfigurationErrorHost_Api_NotServedAndNoSessionServices(string method)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), "/api/v1/sessions");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        factory.Services.GetService(typeof(ApplicationReadiness)).ShouldBeNull();
        factory.Services.GetService(typeof(IApiTokenProvider)).ShouldBeNull();
        File.Exists(Path.Combine(factory.DataRoot, "token")).ShouldBeFalse("the error host writes no token");
    }

    [Fact]
    public async Task ConfigurationErrorHost_Health_Returns200()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ConfigurationErrorHost_ForeignHost_Forbidden()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/startup");
        request.Headers.Host = "evil.example";

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/some/client/route")]
    public async Task ConfigurationErrorHost_ClientRoute_ServesIndex(string path)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("spa");
    }

    [Fact]
    public async Task ConfigurationErrorHost_StaticFile_Served()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/app.js", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
