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
using NSubstitute.ExceptionExtensions;
using SessionInsights.Application.Common;
using SessionInsights.Application.Sessions;
using SessionInsights.Domain.Sessions;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

/// <summary><c>GET /api/v1/sessions/{id}/prompts</c> (#254).</summary>
[Collection("Security")]
public sealed class SessionPromptsEndpointTests(SecurityFixture factory)
{
    private static readonly string Id = Guid.NewGuid().ToString("D");
    private static readonly DateTimeOffset At = new(2026, 1, 10, 12, 0, 0, TimeSpan.Zero);
    private readonly ISessionIndex index = Substitute.For<ISessionIndex>();
    private readonly IStoredSessionPrompts stored = Substitute.For<IStoredSessionPrompts>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private void GiveSession() => index.FindAsync(Id, Arg.Any<CancellationToken>()).Returns(new ValueTask<Session?>(new Session
    {
        Id = Id,
        Source = SessionSource.Claude,
        Title = "a-title-that-stays-out",
        Prompts =
        [
            new SessionPrompt("prompt-id", 0, At, 125, false, null, false),
            new SessionPrompt(null, 1, At.AddMinutes(2), null, false, At.AddMinutes(1), false),
        ],
    }));

    private async Task<(HttpStatusCode Status, bool NoStore, string Body, string? MediaType)> GetAsync(string id, bool token = true, string? origin = null)
    {
        using var app = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddSingleton(index);
            services.AddSingleton(stored);
        }));
        using var client = await app.CreateReadyClientAsync(Ct);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/sessions/{id}/prompts");
        if (token)
        {
            request.Headers.Add("X-Session-Insights-Token", factory.Token);
        }

        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        using var response = await client.SendAsync(request, Ct);
        return (response.StatusCode, response.Headers.CacheControl?.NoStore == true, await response.Content.ReadAsStringAsync(Ct), response.Content.Headers.ContentType?.MediaType);
    }

    private static string[] Keys(JsonElement element) => [.. element.EnumerateObject().Select(p => p.Name)];

    [Fact]
    public async Task Get_AKnownSession_ReturnsExactlyTheFieldsOfTheContract()
    {
        GiveSession();

        var (status, noStore, text, _) = await GetAsync(Id);

        status.ShouldBe(HttpStatusCode.OK);
        noStore.ShouldBeTrue();
        using var body = JsonDocument.Parse(text);
        Keys(body.RootElement).ShouldBe(["sessionId", "source", "transcriptPresent", "prompts"]);
        var prompts = body.RootElement.GetProperty("prompts");
        Keys(prompts[0]).ShouldBe(["index", "at", "day", "contextTokens", "replyMs", "agentWorkingMs", "events"]);
        prompts[0].GetProperty("replyMs").ValueKind.ShouldBe(JsonValueKind.Null);
        prompts[1].GetProperty("contextTokens").ValueKind.ShouldBe(JsonValueKind.Null);
        prompts[1].GetProperty("replyMs").GetInt64().ShouldBe(60_000);
    }

    [Fact]
    public async Task Get_AnEvent_HasOnlyItsKindAndTime()
    {
        index.FindAsync(Id, Arg.Any<CancellationToken>()).Returns(new ValueTask<Session?>(new Session
        {
            Id = Id,
            Source = SessionSource.Claude,
            Prompts = [new SessionPrompt("prompt-id", 0, At, null, false, null, false)],
            Events = [new SessionEvent(SessionEventKind.Compaction, At.AddMinutes(1))],
        }));

        var (status, _, text, _) = await GetAsync(Id);

        status.ShouldBe(HttpStatusCode.OK);
        using var body = JsonDocument.Parse(text);
        var found = body.RootElement.GetProperty("prompts")[0].GetProperty("events")[0];
        Keys(found).ShouldBe(["kind", "at"]);
        found.GetProperty("kind").GetString().ShouldBe("compaction");
        found.GetProperty("at").GetDateTimeOffset().ShouldBe(At.AddMinutes(1));
    }

    [Fact]
    public async Task Get_ASessionWithoutATranscript_ReturnsTheStoredRows()
    {
        stored.ReadAsync(Id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<StoredPrompt>?>(
            [new StoredPrompt("copilot", 0, new DateOnly(2026, 1, 10), 7)]));

        var (status, noStore, text, _) = await GetAsync(Id);

        status.ShouldBe(HttpStatusCode.OK);
        noStore.ShouldBeTrue();
        using var body = JsonDocument.Parse(text);
        body.RootElement.GetProperty("transcriptPresent").GetBoolean().ShouldBeFalse();
        var prompt = body.RootElement.GetProperty("prompts")[0];
        prompt.GetProperty("at").ValueKind.ShouldBe(JsonValueKind.Null);
        prompt.GetProperty("replyMs").ValueKind.ShouldBe(JsonValueKind.Null);
        prompt.GetProperty("day").GetString().ShouldBe("2026-01-10");
    }

    [Fact]
    public async Task Get_WithoutToken_Returns401NotToBeStored()
    {
        var (status, noStore, _, _) = await GetAsync(Id, token: false);

        status.ShouldBe(HttpStatusCode.Unauthorized);
        noStore.ShouldBeTrue();
    }

    [Fact]
    public async Task Get_ForeignOrigin_Returns403NotToBeStored()
    {
        GiveSession();

        var (status, noStore, _, _) = await GetAsync(Id, origin: "https://example.invalid");

        status.ShouldBe(HttpStatusCode.Forbidden);
        noStore.ShouldBeTrue();
    }

    [Fact]
    public async Task Get_AnIdThatIsNotAGuid_Returns400NotToBeStored()
    {
        var (status, noStore, _, mediaType) = await GetAsync("not-a-guid");

        status.ShouldBe(HttpStatusCode.BadRequest);
        noStore.ShouldBeTrue();
        mediaType.ShouldBe("application/problem+json");
    }

    [Fact]
    public async Task Get_AnUnknownSession_Returns404NotToBeStored()
    {
        var (status, noStore, _, mediaType) = await GetAsync(Id);

        status.ShouldBe(HttpStatusCode.NotFound);
        noStore.ShouldBeTrue();
        mediaType.ShouldBe("application/problem+json");
    }

    [Fact]
    public async Task Get_AFailureOfTheIndex_Returns500NotToBeStored()
    {
        index.FindAsync(Id, Arg.Any<CancellationToken>()).Throws(new InvalidOperationException("broken"));

        var (status, noStore, _, mediaType) = await GetAsync(Id);

        status.ShouldBe(HttpStatusCode.InternalServerError);
        noStore.ShouldBeTrue();
        mediaType.ShouldBe("application/problem+json");
    }
}
