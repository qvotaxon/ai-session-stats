using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Infrastructure.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

/// <summary><c>GET /api/v1/usage-history/consent</c> on a fresh host where nobody was asked yet (#555).</summary>
[Collection("IsolatedHost")]
public sealed class UsageHistoryConsentEndpointTests(UsageHistoryReadHostFactory factory) : IClassFixture<UsageHistoryReadHostFactory>
{
    private const string Path = UsageHistoryWeb.Path + "/consent";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ConsentGet_WithToken_Returns200WithBothKindsAndWritesNothing()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);

        var response = await client.GetAsync(Path, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        UsageHistoryWeb.ShouldNotBeStored(response);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var history = body.RootElement.GetProperty("usageHistory");
        history.GetProperty("state").GetString().ShouldBe("not-asked");
        history.GetProperty("asks").GetBoolean().ShouldBeTrue();
        history.GetProperty("version").GetInt32().ShouldBe(1);
        history.GetProperty("revision").GetInt32().ShouldBe(1);
        history.GetProperty("form").GetString().ShouldBe("normal");
        history.GetProperty("text").GetProperty("parts").GetArrayLength().ShouldBeGreaterThan(0);
        history.GetProperty("text").GetProperty("parts")[0].GetProperty("strong").GetBoolean().ShouldBeTrue();
        history.GetProperty("text").GetProperty("moreInformation")[0].GetProperty("heading").GetString().ShouldNotBeNullOrEmpty();
        body.RootElement.GetProperty("agentNames").GetProperty("asks").GetBoolean().ShouldBeFalse();
        var ownSessions = body.RootElement.GetProperty("ownSessions");
        ownSessions.GetProperty("flagRaised").GetBoolean().ShouldBeFalse();
        ownSessions.GetProperty("paused").GetBoolean().ShouldBeFalse();
        ownSessions.GetProperty("notices").GetArrayLength().ShouldBe(0);
        File.Exists(System.IO.Path.Combine(factory.DataRoot, "consents.json")).ShouldBeFalse();
        Directory.Exists(System.IO.Path.Combine(factory.DataRoot, SnapshotFiles.FolderName)).ShouldBeFalse();
    }

    [Fact]
    public async Task ConsentGet_WithoutToken_Returns401()
    {
        using var client = await factory.CreateReadyClientAsync(Ct);

        var response = await client.GetAsync(Path, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        UsageHistoryWeb.ShouldNotBeStored(response);
    }

    [Fact]
    public async Task ConsentGet_ForeignOrigin_Returns403()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        client.DefaultRequestHeaders.Add("Origin", "https://example.invalid");

        var response = await client.GetAsync(Path, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        UsageHistoryWeb.ShouldNotBeStored(response);
    }
}

public sealed class UsageHistoryConsentLockedHostFactory : UsageHistoryApiHostFactory;

[Collection("IsolatedHost")]
public sealed class UsageHistoryConsentLockedEndpointTests(UsageHistoryConsentLockedHostFactory factory) : IClassFixture<UsageHistoryConsentLockedHostFactory>
{
    private const string LockFile = "snapshots.lock";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The form is never guessed: the record of an answer would then name a text that may be wrong.</summary>
    [Fact]
    public async Task ConsentGet_StoreLockHeld_FailsWithoutAPathAndWithoutAForm()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        Directory.CreateDirectory(Path.Combine(factory.DataRoot, SnapshotFiles.FolderName));

        HttpStatusCode status;
        string text;
        await using (new FileStream(Path.Combine(factory.DataRoot, LockFile), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            var response = await client.GetAsync(UsageHistoryWeb.Path + "/consent", Ct);
            UsageHistoryWeb.ShouldNotBeStored(response);
            status = response.StatusCode;
            text = await response.Content.ReadAsStringAsync(Ct);
        }

        status.ShouldBe(HttpStatusCode.InternalServerError);
        text.ShouldNotContain("form");
        text.ShouldNotContain(Path.GetFileName(factory.Root));
        text.ShouldNotContain(LockFile);
    }
}
