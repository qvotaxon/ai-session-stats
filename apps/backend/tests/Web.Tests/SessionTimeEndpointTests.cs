using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Application.Sessions;
using SessionInsights.Domain.Sessions;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

/// <summary><c>GET /api/v1/sessions/{id}/time</c> and <c>GET /api/v1/sessions/live</c> (#256).</summary>
[Collection("Security")]
public sealed class SessionTimeEndpointTests(SecurityFixture factory)
{
    private static readonly string Id = Guid.NewGuid().ToString("D");
    private readonly ISessionIndex index = Substitute.For<ISessionIndex>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private void GiveSession()
    {
        var at = DateTimeOffset.UtcNow;
        var session = new Session
        {
            Id = Id,
            Source = SessionSource.Copilot,
            Title = "title",
            Project = "project",
            Timing = new SessionTiming(
                new AgentTime(1, null, 2, 3, 4),
                [new SubagentTime("explore", new AgentTime(5, null, 0, null, 0))],
                [new ActivityWindow(at, at)],
                new LiveSignal(at, false, true, false, null, false)),
        };
        index.FindAsync(Id, Arg.Any<CancellationToken>()).Returns(new ValueTask<Session?>(session));
        index.GetAllAsync(Arg.Any<CancellationToken>()).Returns(new ValueTask<IReadOnlyList<Session>>([session]));
    }

    private async Task<(HttpStatusCode Status, bool NoStore, string Body)> GetAsync(string path, bool token = true, string? origin = null)
    {
        using var app = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton(index)));
        using var client = await app.CreateReadyClientAsync(Ct);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/sessions/{path}");
        if (token)
        {
            request.Headers.Add("X-Session-Insights-Token", factory.Token);
        }

        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        using var response = await client.SendAsync(request, Ct);
        return (response.StatusCode, response.Headers.CacheControl?.NoStore == true, await response.Content.ReadAsStringAsync(Ct));
    }

    private static string[] Keys(JsonElement element) => [.. element.EnumerateObject().Select(p => p.Name)];

    [Fact]
    public async Task Time_AKnownSession_ReturnsExactlyTheFieldsOfTheContract()
    {
        GiveSession();

        var (status, noStore, text) = await GetAsync($"{Id}/time");

        status.ShouldBe(HttpStatusCode.OK);
        noStore.ShouldBeTrue();
        using var body = JsonDocument.Parse(text);
        Keys(body.RootElement).ShouldBe(["sessionId", "source", "main", "subagents", "otherActiveSessions"]);
        var main = body.RootElement.GetProperty("main");
        Keys(main).ShouldBe(["workingMs", "blockedMs", "waitingOnSubagentsMs", "userTurnMs", "otherMs"]);
        main.GetProperty("blockedMs").ValueKind.ShouldBe(JsonValueKind.Null);
        Keys(body.RootElement.GetProperty("subagents")[0]).ShouldBe(["index", "type", "workingMs", "blockedMs", "waitingOnSubagentsMs", "otherMs"]);
        body.RootElement.GetProperty("otherActiveSessions").GetInt32().ShouldBe(0);
    }

    [Fact]
    public async Task Live_ReturnsExactlyTheFieldsOfTheContract()
    {
        GiveSession();

        var (status, noStore, text) = await GetAsync("live");

        status.ShouldBe(HttpStatusCode.OK);
        noStore.ShouldBeTrue();
        using var body = JsonDocument.Parse(text);
        Keys(body.RootElement).ShouldBe(["sessions"]);
        var live = body.RootElement.GetProperty("sessions")[0];
        Keys(live).ShouldBe(["id", "source", "title", "project", "state"]);
        live.GetProperty("state").GetString().ShouldBe("working");
    }

    [Theory]
    [InlineData("live")]
    [InlineData("live/")]
    [InlineData("{id}/time")]
    [InlineData("{id}/time/")]
    public async Task Get_WithoutToken_Returns401NotToBeStored(string path)
    {
        var (status, noStore, _) = await GetAsync(path.Replace("{id}", Id), token: false);

        status.ShouldBe(HttpStatusCode.Unauthorized);
        noStore.ShouldBeTrue();
    }

    [Theory]
    [InlineData("live")]
    [InlineData("{id}/time")]
    public async Task Get_ForeignOrigin_Returns403NotToBeStored(string path)
    {
        var (status, noStore, _) = await GetAsync(path.Replace("{id}", Id), origin: "https://example.invalid");

        status.ShouldBe(HttpStatusCode.Forbidden);
        noStore.ShouldBeTrue();
    }

    [Theory]
    [InlineData("not-a-guid/time", HttpStatusCode.BadRequest)]
    [InlineData("{id}/time", HttpStatusCode.NotFound)]
    public async Task Time_ABadOrUnknownId_IsRefusedNotToBeStored(string path, HttpStatusCode expected)
    {
        var (status, noStore, _) = await GetAsync(path.Replace("{id}", Id));

        status.ShouldBe(expected);
        noStore.ShouldBeTrue();
    }
}
