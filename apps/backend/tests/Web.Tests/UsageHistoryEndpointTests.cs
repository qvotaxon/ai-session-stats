using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Security;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

internal static class UsageHistoryWeb
{
    public const string Path = "/api/v1/usage-history";

    public static async Task<HttpClient> ClientAsync(UsageHistoryApiHostFactory factory, CancellationToken ct)
    {
        var client = await factory.CreateReadyClientAsync(ct);
        client.DefaultRequestHeaders.Add("X-Session-Insights-Token", factory.Services.GetRequiredService<IApiTokenProvider>().Token);
        return client;
    }

    public static void ShouldNotBeStored(HttpResponseMessage response) => response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
}

/// <summary><c>GET /api/v1/usage-history</c> on a fresh host where nobody was asked for consent yet (#554).</summary>
[Collection("IsolatedHost")]
public sealed class UsageHistoryEndpointTests(UsageHistoryReadHostFactory factory) : IClassFixture<UsageHistoryReadHostFactory>
{
    private const string Path = UsageHistoryWeb.Path;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Green on the first run, on purpose: ApiTokenMiddleware answers every /api path before routing, so these two need no code of this
    // step. They are pinned by the mutations that exempt the prefix from the token check (M44) and the Origin check (M45).
    [Fact]
    public async Task UsageHistoryGet_WithoutToken_Returns401()
    {
        using var client = await factory.CreateReadyClientAsync(Ct);

        var response = await client.GetAsync(Path, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
    }

    [Fact]
    public async Task UsageHistoryGet_ForeignOrigin_Returns403()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        client.DefaultRequestHeaders.Add("Origin", "https://example.invalid");

        var response = await client.GetAsync(Path, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
    }

    [Fact]
    public async Task UsageHistoryGet_WithToken_Returns200()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);

        var response = await client.GetAsync(Path, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var root = body.RootElement;
        root.GetProperty("usageHistory").GetString().ShouldBe("not-asked");
        root.GetProperty("clearPending").GetBoolean().ShouldBeFalse();
        root.GetProperty("summary").GetProperty("rows").GetInt32().ShouldBe(0);
        root.TryGetProperty("heldSessions", out _).ShouldBeFalse();
        System.IO.Path.GetFullPath(root.GetProperty("dataFolder").GetString()!).ShouldBe(System.IO.Path.GetFullPath(factory.DataRoot));
        var newKey = root.GetProperty("actions").GetProperty("newProjectKey");
        newKey.GetProperty("available").GetBoolean().ShouldBeFalse();
        newKey.GetProperty("reason").GetString().ShouldBe("history-not-recording");
        var clear = root.GetProperty("actions").GetProperty("clear");
        clear.GetProperty("available").GetBoolean().ShouldBeFalse();
        clear.GetProperty("reason").GetString().ShouldBe("nothing-to-clear");
    }

    [Theory]
    [InlineData("GET", "answered")]
    [InlineData("GET", "no-token")]
    [InlineData("GET", "foreign-origin")]
    [InlineData("DELETE", "answered")]
    [InlineData("DELETE", "no-token")]
    [InlineData("DELETE", "foreign-origin")]
    [InlineData("POST", "answered")]
    [InlineData("POST", "no-token")]
    [InlineData("POST", "foreign-origin")]
    public async Task UsageHistoryEndpoints_SetNoStore(string method, string case_)
    {
        using var client = case_ == "no-token" ? await factory.CreateReadyClientAsync(Ct) : await UsageHistoryWeb.ClientAsync(factory, Ct);
        if (case_ == "foreign-origin")
        {
            client.DefaultRequestHeaders.Add("Origin", "https://example.invalid");
        }

        var response = method switch
        {
            "DELETE" => await client.DeleteAsync(Path, Ct),
            "POST" => await client.PostAsync(Path + "/project-key", null, Ct),
            _ => await client.GetAsync(Path, Ct),
        };

        response.StatusCode.ShouldBe(case_ switch
        {
            "no-token" => HttpStatusCode.Unauthorized,
            "foreign-origin" => HttpStatusCode.Forbidden,
            _ when method == "POST" => HttpStatusCode.Conflict, // a fresh host records nothing, so the new key is refused
            _ => HttpStatusCode.OK,
        });
        UsageHistoryWeb.ShouldNotBeStored(response);
    }

    // Green on the first run, like the GET pair above: pinned by M44 and M45.
    [Fact]
    public async Task UsageHistoryDelete_WithoutToken_Returns401()
    {
        using var client = await factory.CreateReadyClientAsync(Ct);

        var response = await client.DeleteAsync(Path, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
    }

    [Fact]
    public async Task UsageHistoryDelete_ForeignOrigin_Returns403()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        client.DefaultRequestHeaders.Add("Origin", "https://example.invalid");

        var response = await client.DeleteAsync(Path, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
    }

    // Green on the first run, pinned by M44 and M45 like the pairs above.
    [Fact]
    public async Task UsageHistoryProjectKey_WithoutToken_Returns401()
    {
        using var client = await factory.CreateReadyClientAsync(Ct);

        var response = await client.PostAsync(Path + "/project-key", null, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
    }

    [Fact]
    public async Task UsageHistoryProjectKey_ForeignOrigin_Returns403()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        client.DefaultRequestHeaders.Add("Origin", "https://example.invalid");

        var response = await client.PostAsync(Path + "/project-key", null, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
    }
}

public sealed class UsageHistoryHeldSessionsHostFactory : UsageHistoryApiHostFactory;

[Collection("IsolatedHost")]
public sealed class UsageHistoryHeldSessionsEndpointTests(UsageHistoryHeldSessionsHostFactory factory) : IClassFixture<UsageHistoryHeldSessionsHostFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UsageHistoryGet_HeldSessions_NoSessionIdInBody()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        var sessionId = Guid.NewGuid().ToString("D");
        var key = new SessionKey("claude", sessionId);
        var tracker = factory.Services.GetRequiredService<HeldSessionTracker>();
        tracker.Apply(new HeldPassOutcome(true, [key], [], [new HeldSession(key.Source, key.SessionId, HoldReason.FileMissing)]));
        tracker.Count.ShouldBe(1);

        var response = await client.GetAsync(UsageHistoryWeb.Path, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var text = await response.Content.ReadAsStringAsync(Ct);
        using var body = JsonDocument.Parse(text);
        body.RootElement.GetProperty("heldSessions").GetInt32().ShouldBe(1);
        text.ShouldNotContain(sessionId);
    }
}

public sealed class UsageHistoryNamesHostFactory : UsageHistoryApiHostFactory;

[Collection("IsolatedHost")]
public sealed class UsageHistoryNamesEndpointTests(UsageHistoryNamesHostFactory factory) : IClassFixture<UsageHistoryNamesHostFactory>
{
    private const string SkillName = "distinctive-skill-name";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UsageHistoryGet_NamesStored_BodyHoldsNoName()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        await TrendsSeed.GiveAsync(factory, ConsentKinds.UsageHistory, Ct);
        await TrendsSeed.GiveAsync(factory, ConsentKinds.AgentNames, Ct);
        await TrendsSeed.StoreAsync(factory, SkillName, Ct);
        Directory.EnumerateFiles(System.IO.Path.Combine(factory.DataRoot, "snapshots"), "*", SearchOption.AllDirectories)
            .Any(file => File.ReadAllText(file).Contains(SkillName, StringComparison.Ordinal))
            .ShouldBeTrue("the name file should hold the sentinel");

        var response = await client.GetAsync(UsageHistoryWeb.Path, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var text = await response.Content.ReadAsStringAsync(Ct);
        using var body = JsonDocument.Parse(text);
        body.RootElement.GetProperty("summary").GetProperty("namesHeld").GetBoolean().ShouldBeTrue();
        text.ShouldNotContain(SkillName);
    }
}

public sealed class UsageHistoryHeldFileHostFactory : UsageHistoryApiHostFactory;

[Collection("IsolatedHost")]
public sealed class UsageHistoryHeldFileEndpointTests(UsageHistoryHeldFileHostFactory factory) : IClassFixture<UsageHistoryHeldFileHostFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UsageHistoryGet_MonthFileHeldByAnotherProgram_Returns200WithRowCountsNull()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        await TrendsSeed.GiveAsync(factory, ConsentKinds.UsageHistory, Ct);
        await TrendsSeed.GiveAsync(factory, ConsentKinds.AgentNames, Ct);
        await TrendsSeed.StoreAsync(factory, "any-skill", Ct);
        var month = Directory.GetFiles(System.IO.Path.Combine(factory.DataRoot, "snapshots"), "*.jsonl").Single();

        HttpResponseMessage response;
        string text;
        await using (new FileStream(month, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            response = await client.GetAsync(UsageHistoryWeb.Path, Ct);
            text = await response.Content.ReadAsStringAsync(Ct);
        }

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        UsageHistoryWeb.ShouldNotBeStored(response);
        using var body = JsonDocument.Parse(text);
        var root = body.RootElement;
        root.GetProperty("clearPending").GetBoolean().ShouldBeFalse();
        root.GetProperty("dataFolder").GetString().ShouldNotBeNullOrEmpty();
        var summary = root.GetProperty("summary");
        summary.GetProperty("rows").ValueKind.ShouldBe(JsonValueKind.Null);
        summary.GetProperty("months").ValueKind.ShouldBe(JsonValueKind.Null);
        text.ShouldNotContain("jsonl");
    }
}
