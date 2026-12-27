using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Domain.Sessions;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

[Collection("Security")]
public sealed class OpenInDesktopEndpointTests(SecurityFixture factory)
{
    private static readonly string Id = Guid.NewGuid().ToString("D");
    private readonly IClaudeDesktopLauncher desktop = Substitute.For<IClaudeDesktopLauncher>();

    private WebApplicationFactory<Program> Create()
    {
        var index = Substitute.For<ISessionIndex>();
        index.FindAsync(Id, Arg.Any<CancellationToken>()).Returns(new ValueTask<Session?>(new Session
        {
            Id = Id, Source = SessionSource.Claude, Cwd = @"C:\work\repo", LastActivityAt = DateTimeOffset.UnixEpoch,
        }));
        var folders = Substitute.For<ITerminalLauncher>();
        folders.FolderExists(Arg.Any<string>()).Returns(true);
        return factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddSingleton(index);
            services.AddSingleton(folders);
            services.AddSingleton(desktop);
        }));
    }

    private async Task<HttpStatusCode> Post(string id, bool token = true, string? origin = null)
    {
        using var app = Create();
        using var client = await app.CreateReadyClientAsync(TestContext.Current.CancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/sessions/{id}/open-in-desktop") { Content = JsonContent.Create(new { force = false }) };
        if (token) { request.Headers.Add("X-Session-Insights-Token", factory.Token); }
        if (origin is not null) { request.Headers.Add("Origin", origin); }
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }

    private void NothingOpened() => desktop.DidNotReceiveWithAnyArgs().OpenAsync(default!, default!, default);

    [Fact]
    public async Task Opens_the_session_and_answers_204()
    {
        (await Post(Id)).ShouldBe(HttpStatusCode.NoContent);
        await desktop.Received(1).OpenAsync(Id, @"C:\work\repo", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Needs_the_api_token()
    {
        (await Post(Id, token: false)).ShouldBe(HttpStatusCode.Unauthorized);
        NothingOpened();
    }

    [Fact]
    public async Task A_foreign_origin_gets_403_even_with_the_token()
    {
        (await Post(Id, origin: "https://evil.example")).ShouldBe(HttpStatusCode.Forbidden);
        NothingOpened();
    }

    [Fact]
    public async Task An_id_that_is_not_a_guid_gets_400()
    {
        (await Post("not-a-guid")).ShouldBe(HttpStatusCode.BadRequest);
        NothingOpened();
    }

    [Fact]
    public async Task A_refusal_by_the_cli_gets_422()
    {
        desktop.OpenAsync(Id, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromException(new UnprocessableException("no")));

        (await Post(Id)).ShouldBe(HttpStatusCode.UnprocessableEntity);
    }
}
