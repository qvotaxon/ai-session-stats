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

public sealed class TrendsHostFactory : IsolatedHostFactory;

/// <summary><c>GET /api/v1/trends</c> on a host where nobody was asked for consent yet (#550).</summary>
[Collection("IsolatedHost")]
public sealed class TrendsEndpointTests(TrendsHostFactory factory) : IClassFixture<TrendsHostFactory>
{
    private const string Path = "/api/v1/trends";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<HttpClient> ClientAsync()
    {
        var client = await factory.CreateReadyClientAsync(Ct);
        client.DefaultRequestHeaders.Add("X-Session-Insights-Token", factory.Services.GetRequiredService<IApiTokenProvider>().Token);
        return client;
    }

    private static void ShouldNotBeStored(HttpResponseMessage response) => response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();

    [Fact]
    public async Task Get_WithToken_Returns200WithoutSeriesAndWithoutHeldSessions()
    {
        using var client = await ClientAsync();

        var response = await client.GetAsync(Path, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        ShouldNotBeStored(response);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        body.RootElement.GetProperty("usageHistory").GetString().ShouldBe("not-asked");
        body.RootElement.GetProperty("clearPending").GetBoolean().ShouldBeFalse();
        body.RootElement.GetProperty("storeUnreadable").GetBoolean().ShouldBeFalse();
        body.RootElement.GetProperty("sources").GetArrayLength().ShouldBe(0);
        body.RootElement.TryGetProperty("heldSessions", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task Get_WithoutToken_Returns401()
    {
        using var client = await factory.CreateReadyClientAsync(Ct);

        var response = await client.GetAsync(Path, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        ShouldNotBeStored(response);
    }

    [Fact]
    public async Task Get_ForeignOrigin_Returns403()
    {
        using var client = await ClientAsync();
        client.DefaultRequestHeaders.Add("Origin", "https://example.invalid");

        var response = await client.GetAsync(Path, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        ShouldNotBeStored(response);
    }

    [Theory]
    [InlineData("?from=yesterday")]
    [InlineData("?from=2026-12-02&to=2026-12-01")]
    [InlineData("?from=2026-12-01")]
    [InlineData("?source=cursor")]
    [InlineData("?project=app")]
    public async Task Get_BadQuery_Returns400ProblemDetails(string query)
    {
        using var client = await ClientAsync();

        var response = await client.GetAsync(Path + query, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        ShouldNotBeStored(response);
    }
}

public sealed class TrendsHistoryHostFactory : IsolatedHostFactory;

/// <summary>The same endpoint with both consents given and a stored row with a skill name.</summary>
[Collection("IsolatedHost")]
public sealed class TrendsHistoryEndpointTests(TrendsHistoryHostFactory factory) : IClassFixture<TrendsHistoryHostFactory>
{
    private const string Path = "/api/v1/trends";
    private const string SkillName = "distinctive-skill-name";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<HttpClient> SeededClientAsync()
    {
        var client = await factory.CreateReadyClientAsync(Ct);
        client.DefaultRequestHeaders.Add("X-Session-Insights-Token", factory.Services.GetRequiredService<IApiTokenProvider>().Token);

        await TrendsSeed.GiveAsync(factory, ConsentKinds.UsageHistory, Ct);
        await TrendsSeed.GiveAsync(factory, ConsentKinds.AgentNames, Ct);
        await TrendsSeed.StoreAsync(factory, SkillName, Ct);
        return client;
    }

    [Fact]
    public async Task Get_NamesStoredAndGiven_ReturnsFiguresWithoutAnyName()
    {
        using var client = await SeededClientAsync();

        var response = await client.GetAsync(Path, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var text = await response.Content.ReadAsStringAsync(Ct);
        text.ShouldContain("\"skillInvocations\":1");
        text.ShouldContain("\"reasoningTokens\":null");
        text.ShouldNotContain(SkillName);
    }

    [Fact]
    public async Task Get_StoredHooks_AreReturnedAsHooksAndHookFailures()
    {
        using var client = await SeededClientAsync();

        var response = await client.GetAsync(Path, Ct);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var week = body.RootElement.GetProperty("sources")[0].GetProperty("weeks").EnumerateArray().Last();
        week.GetProperty("hooks").GetInt64().ShouldBe(4);
        week.GetProperty("hookFailures").GetInt64().ShouldBe(3);
    }

    [Fact]
    public async Task Get_MonthFileHeldByAnotherProgram_Returns500WithoutAPath()
    {
        using var client = await SeededClientAsync();
        var month = Directory.GetFiles(System.IO.Path.Combine(factory.DataRoot, "snapshots"), "*.jsonl").Single();

        HttpResponseMessage response;
        await using (new FileStream(month, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            response = await client.GetAsync(Path, Ct);
        }

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        var text = await response.Content.ReadAsStringAsync(Ct);
        text.ShouldNotContain("jsonl");
        text.ShouldNotContain(System.IO.Path.GetFileName(factory.Root));
    }
}

public sealed class TrendNamesHostFactory : IsolatedHostFactory;

/// <summary><c>GET /api/v1/trends/names</c> on a host where nobody was asked for consent yet (#640).</summary>
[Collection("IsolatedHost")]
public sealed class TrendNamesEndpointTests(TrendNamesHostFactory factory) : IClassFixture<TrendNamesHostFactory>
{
    private const string Path = "/api/v1/trends/names";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<HttpClient> ClientAsync()
    {
        var client = await factory.CreateReadyClientAsync(Ct);
        client.DefaultRequestHeaders.Add("X-Session-Insights-Token", factory.Services.GetRequiredService<IApiTokenProvider>().Token);
        return client;
    }

    private static void ShouldNotBeStored(HttpResponseMessage response) => response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();

    [Fact]
    public async Task Get_WithToken_Returns200WithoutSources()
    {
        using var client = await ClientAsync();

        var response = await client.GetAsync(Path, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        ShouldNotBeStored(response);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        body.RootElement.GetProperty("usageHistory").GetString().ShouldBe("not-asked");
        body.RootElement.GetProperty("agentNames").GetString().ShouldBe("not-asked");
        body.RootElement.GetProperty("clearPending").GetBoolean().ShouldBeFalse();
        body.RootElement.GetProperty("storeUnreadable").GetBoolean().ShouldBeFalse();
        body.RootElement.GetProperty("sources").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task Get_WithoutToken_Returns401()
    {
        using var client = await factory.CreateReadyClientAsync(Ct);

        var response = await client.GetAsync(Path, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        ShouldNotBeStored(response);
    }

    [Fact]
    public async Task Get_ForeignOrigin_Returns403()
    {
        using var client = await ClientAsync();
        client.DefaultRequestHeaders.Add("Origin", "https://example.invalid");

        var response = await client.GetAsync(Path, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        ShouldNotBeStored(response);
    }

    [Fact]
    public async Task Get_BadQuery_Returns400ProblemDetails()
    {
        using var client = await ClientAsync();

        var response = await client.GetAsync(Path + "?source=cursor", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        ShouldNotBeStored(response);
    }

    [Fact]
    public async Task Get_NotAWholeWeek_Returns400ProblemDetails()
    {
        using var client = await ClientAsync();

        var response = await client.GetAsync(Path + "?to=2026-12-05", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        ShouldNotBeStored(response);
    }
}

public sealed class TrendNamesLostRecordHostFactory : IsolatedHostFactory;

/// <summary>Stored names with and without the record of their consent (#640; the store returns name rows whatever the consent says).</summary>
[Collection("IsolatedHost")]
public sealed class TrendNamesLostRecordEndpointTests(TrendNamesLostRecordHostFactory factory)
    : IClassFixture<TrendNamesLostRecordHostFactory>
{
    private const string Path = "/api/v1/trends/names";
    private const string SkillName = "distinctive-skill-name";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Get_NamesHeldAfterALostRecord_ReturnsNoNameUntilNamesAreGivenAgain()
    {
        using var client = await factory.CreateReadyClientAsync(Ct);
        client.DefaultRequestHeaders.Add("X-Session-Insights-Token", factory.Services.GetRequiredService<IApiTokenProvider>().Token);
        await TrendsSeed.GiveAsync(factory, ConsentKinds.UsageHistory, Ct);
        await TrendsSeed.GiveAsync(factory, ConsentKinds.AgentNames, Ct);
        await TrendsSeed.StoreAsync(factory, SkillName, Ct);
        (await client.GetStringAsync(Path, Ct)).ShouldContain(SkillName);

        File.Delete(System.IO.Path.Combine(factory.DataRoot, "consents.json"));
        await TrendsSeed.GiveAsync(factory, ConsentKinds.UsageHistory, Ct);
        var store = factory.Services.GetRequiredService<ISnapshotStore>();
        (await store.ReadAsync(Ct)).Names.ShouldContain(n => n.Name == SkillName);

        var text = await client.GetStringAsync(Path, Ct);

        text.ShouldContain("\"usageHistory\":\"given\"");
        text.ShouldContain("\"sources\":[]");
        text.ShouldNotContain(SkillName);
    }
}

/// <summary>Gives consent and stores one row with a skill name, through the services of a test host.</summary>
internal static class TrendsSeed
{
    public static async Task GiveAsync(IsolatedHostFactory factory, string kind, CancellationToken ct)
    {
        var consent = factory.Services.GetRequiredService<IConsentService>();
        var catalogue = ConsentCatalogue.Default;
        var shown = new ConsentShown(
            catalogue.CurrentVersion(kind), catalogue.CurrentRevision(kind),
            ConsentTextVariant.DefaultFolder, ConsentTextForm.Normal, ConsentSurface.Prompt);
        (await consent.GiveAsync(kind, shown, ct)).ShouldBe(ConsentChangeResult.Done);
    }

    public static async Task StoreAsync(IsolatedHostFactory factory, string skillName, CancellationToken ct)
    {
        var store = factory.Services.GetRequiredService<ISnapshotStore>();
        var ids = factory.Services.GetRequiredService<IContributionIdBuilder>();
        var hasher = (await store.GetProjectHasherAsync(ct)).ShouldNotBeNull();
        var day = DateOnly.FromDateTime(DateTime.Now);
        var fileKey = ids.FileKey(null);
        var row = new ContributionRecord
        {
            ContributionId = ids.ForSlice("claude", "s1", fileKey, day, "m1"),
            Source = "claude",
            SessionId = "s1",
            Day = day,
            Model = "m1",
            InputTokens = 5,
            SkillInvocations = 1,
            Hooks = 4,
            HookFailures = 3,
            ProjectHash = hasher.Hash("C:/work/app"),
            SaltId = hasher.SaltId,
            ReadKind = ReadKind.Complete,
            SchemaVersion = 1,
            FileKey = fileKey,
        };
        var written = await store.UpsertAsync(
            [row],
            [new NameRecord(row.ContributionId, "skill", skillName, 1)],
            [new SessionRead("claude", "s1", false, [new FileRead(fileKey, ReadKind.Complete)])],
            DateTimeOffset.UtcNow,
            ct);
        written.Result.ShouldBe(SnapshotStoreResult.Written);
        (await store.ReadAsync(ct)).Names.ShouldContain(n => n.Name == skillName);
    }
}
