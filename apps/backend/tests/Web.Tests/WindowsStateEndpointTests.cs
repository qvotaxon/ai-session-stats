using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Security;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

public sealed class WindowsStateHostFactory : IsolatedHostFactory;

/// <summary>
/// The Windows state of the notifications in the existing settings read. The status file is written by another process, so every
/// test sets the file it needs first (the host and its data folder are shared by the tests of this class).
/// </summary>
[Collection("IsolatedHost")]
public sealed class WindowsStateEndpointTests(WindowsStateHostFactory factory) : IClassFixture<WindowsStateHostFactory>
{
    private const string SettingsPath = "/api/v1/settings";

    private string StateFile => Path.Combine(factory.DataRoot, "notifications-state.json");

    private void WriteState(string content, TimeSpan? age = null)
    {
        Directory.CreateDirectory(factory.DataRoot);
        File.WriteAllText(StateFile, content);
        File.SetLastWriteTimeUtc(StateFile, DateTime.UtcNow - (age ?? TimeSpan.FromSeconds(1)));
    }

    private void RemoveState()
    {
        if (File.Exists(StateFile))
        {
            File.Delete(StateFile);
        }
    }

    private async Task<HttpClient> AuthorizedClient()
    {
        var client = factory.CreateClient();
        await factory.Services.GetRequiredService<ApplicationReadiness>().WaitAsync(TestContext.Current.CancellationToken);
        client.DefaultRequestHeaders.Add("X-Session-Insights-Token", factory.Services.GetRequiredService<IApiTokenProvider>().Token);
        return client;
    }

    private static async Task<string> Body(HttpClient client)
    {
        using var response = await client.GetAsync(SettingsPath, TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    }

    private static string StateOf(string body)
    {
        using var document = JsonDocument.Parse(body);
        return document.RootElement.GetProperty("notifications").GetProperty("windowsState").GetString()!;
    }

    [Fact]
    public async Task Without_the_token_the_settings_read_is_unauthorized_and_with_it_the_state_is_served()
    {
        WriteState("""{"windowsState":"DisabledByGroupPolicy"}""");

        using var anonymous = factory.CreateClient();
        using var denied = await anonymous.GetAsync(SettingsPath, TestContext.Current.CancellationToken);
        denied.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await denied.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldNotContain("DisabledByGroupPolicy");
        (await denied.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldNotContain("disabled-by-group-policy");

        using var client = await AuthorizedClient();
        StateOf(await Body(client)).ShouldBe("disabled-by-group-policy");
    }

    [Theory]
    [InlineData("Enabled", "enabled")]
    [InlineData("DisabledForApplication", "disabled-for-application")]
    [InlineData("DisabledForUser", "disabled-for-user")]
    [InlineData("DisabledByGroupPolicy", "disabled-by-group-policy")]
    [InlineData("DisabledByManifest", "disabled-by-manifest")]
    [InlineData("NotRegistered", "not-registered")]
    [InlineData("Unknown", "unknown")]
    public async Task Each_closed_value_reaches_the_dashboard_as_its_wire_value(string written, string wire)
    {
        using var client = await AuthorizedClient();
        WriteState($$"""{"windowsState":"{{written}}"}""");

        StateOf(await Body(client)).ShouldBe(wire);
    }

    [Fact]
    public async Task The_notifications_object_only_gains_the_windows_state()
    {
        using var client = await AuthorizedClient();
        WriteState("""{"windowsState":"Enabled"}""");

        using var document = JsonDocument.Parse(await Body(client));

        var notifications = document.RootElement.GetProperty("notifications");
        notifications.EnumerateObject().Select(p => p.Name).Order().ShouldBe(["enabled", "windowsState"]);
        notifications.GetProperty("enabled").ValueKind.ShouldBeOneOf(JsonValueKind.True, JsonValueKind.False);
        document.RootElement.GetProperty("terminal").GetString().ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task A_missing_file_gives_unknown()
    {
        using var client = await AuthorizedClient();
        RemoveState();

        StateOf(await Body(client)).ShouldBe("unknown");
    }

    [Fact]
    public async Task A_stale_file_gives_unknown()
    {
        using var client = await AuthorizedClient();
        WriteState("""{"windowsState":"Enabled"}""", TimeSpan.FromMinutes(5));

        StateOf(await Body(client)).ShouldBe("unknown");
    }

    [Fact]
    public async Task A_file_dated_in_the_future_gives_unknown()
    {
        using var client = await AuthorizedClient();
        WriteState("""{"windowsState":"Enabled"}""", TimeSpan.FromHours(-1));

        StateOf(await Body(client)).ShouldBe("unknown");
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"windowsState":7}""")]
    [InlineData("""{"windowsState":"Enabled","extra":"x"}""")]
    public async Task A_corrupt_or_wrongly_shaped_file_gives_unknown_not_an_error(string content)
    {
        using var client = await AuthorizedClient();
        WriteState(content);

        StateOf(await Body(client)).ShouldBe("unknown");
    }

    [Fact]
    public async Task A_file_the_writer_still_holds_open_gives_unknown_or_the_state_but_never_an_error()
    {
        using var client = await AuthorizedClient();
        WriteState("""{"windowsState":"Enabled"}""");

        using var held = new FileStream(StateFile, FileMode.Open, FileAccess.Read, FileShare.None);
        var heldState = StateOf(await Body(client));

        heldState.ShouldBe("unknown");
    }

    [Fact]
    public async Task A_file_the_writer_is_replacing_is_still_read()
    {
        using var client = await AuthorizedClient();
        WriteState("""{"windowsState":"Enabled"}""");

        using var writer = new FileStream(StateFile, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);

        StateOf(await Body(client)).ShouldBe("enabled");
    }

    [Theory]
    [InlineData(300)]
    [InlineData(100_000)]
    public async Task Text_from_the_file_never_reaches_the_response(int length)
    {
        using var client = await AuthorizedClient();
        var hostile = "HOSTILE-" + new string('H', length);

        foreach (var content in new[] { $$"""{"windowsState":"{{hostile}}"}""", $$"""{"windowsState":"Enabled","{{hostile}}":"{{hostile}}"}""", hostile })
        {
            WriteState(content);

            var body = await Body(client);

            StateOf(body).ShouldBe("unknown");
            body.ShouldNotContain("HOSTILE-");
        }
    }
}
