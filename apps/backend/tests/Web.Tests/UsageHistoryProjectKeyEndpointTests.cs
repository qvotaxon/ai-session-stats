using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Shouldly;
using SessionInsights.Application.Snapshots;
using Xunit;

namespace SessionInsights.Web.Tests;

internal static class UsageHistoryProjectKeyWeb
{
    public const string Path = UsageHistoryWeb.Path + "/project-key";

    public static string Salt(UsageHistoryApiHostFactory factory) => System.IO.Path.Combine(UsageHistoryClearWeb.Snapshots(factory), "salt.json");

    public static async Task<(string? Available, string? Reason, string? ProjectKey)> ReadAsync(HttpClient client, CancellationToken ct)
    {
        using var body = await UsageHistoryClearWeb.GetAsync(client, ct);
        var key = body.RootElement.GetProperty("actions").GetProperty("newProjectKey");
        return (key.GetProperty("available").GetBoolean().ToString(), key.GetProperty("reason").GetString(), body.RootElement.GetProperty("projectKey").GetString());
    }
}

public sealed class UsageHistoryProjectKeyCreatedHostFactory : UsageHistoryApiHostFactory;

[Collection("IsolatedHost")]
public sealed class UsageHistoryProjectKeyCreatedEndpointTests(UsageHistoryProjectKeyCreatedHostFactory factory) : IClassFixture<UsageHistoryProjectKeyCreatedHostFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UsageHistoryProjectKey_SaltMissingWhileGiven_Returns200Created()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        await TrendsSeed.GiveAsync(factory, ConsentKinds.UsageHistory, Ct);
        File.Delete(UsageHistoryProjectKeyWeb.Salt(factory));
        File.Exists(UsageHistoryProjectKeyWeb.Salt(factory)).ShouldBeFalse("the salt file is gone");
        (await UsageHistoryProjectKeyWeb.ReadAsync(client, Ct)).ShouldBe(("True", null, "missing"));

        var response = await client.PostAsync(UsageHistoryProjectKeyWeb.Path, null, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        UsageHistoryWeb.ShouldNotBeStored(response);
        using var answer = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        answer.RootElement.GetProperty("result").GetString().ShouldBe("created");
        File.Exists(UsageHistoryProjectKeyWeb.Salt(factory)).ShouldBeTrue("a new key was written");
        (await UsageHistoryProjectKeyWeb.ReadAsync(client, Ct)).ShouldBe(("False", "project-key-present", "present"));
    }
}

public sealed class UsageHistoryProjectKeyPresentHostFactory : UsageHistoryApiHostFactory;

[Collection("IsolatedHost")]
public sealed class UsageHistoryProjectKeyPresentEndpointTests(UsageHistoryProjectKeyPresentHostFactory factory) : IClassFixture<UsageHistoryProjectKeyPresentHostFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UsageHistoryProjectKey_SaltPresent_Returns409ProjectKeyPresentWithoutPath()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        await TrendsSeed.GiveAsync(factory, ConsentKinds.UsageHistory, Ct);
        File.Exists(UsageHistoryProjectKeyWeb.Salt(factory)).ShouldBeTrue("a give creates the key");
        var before = await File.ReadAllBytesAsync(UsageHistoryProjectKeyWeb.Salt(factory), Ct);

        var response = await client.PostAsync(UsageHistoryProjectKeyWeb.Path, null, Ct);

        await UsageHistoryClearWeb.ShouldBeConflictWithoutPathAsync(response, factory, "project-key-present", Ct);
        (await File.ReadAllBytesAsync(UsageHistoryProjectKeyWeb.Salt(factory), Ct)).ShouldBe(before, "the key is not replaced");
    }
}

public sealed class UsageHistoryProjectKeyNotGivenHostFactory : UsageHistoryApiHostFactory;

[Collection("IsolatedHost")]
public sealed class UsageHistoryProjectKeyNotGivenEndpointTests(UsageHistoryProjectKeyNotGivenHostFactory factory) : IClassFixture<UsageHistoryProjectKeyNotGivenHostFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UsageHistoryProjectKey_NotGiven_Returns409HistoryNotRecording()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        Directory.Exists(UsageHistoryClearWeb.Snapshots(factory)).ShouldBeFalse("nothing was asked or stored");

        var response = await client.PostAsync(UsageHistoryProjectKeyWeb.Path, null, Ct);

        await UsageHistoryClearWeb.ShouldBeConflictWithoutPathAsync(response, factory, "history-not-recording", Ct);
        Directory.Exists(UsageHistoryClearWeb.Snapshots(factory)).ShouldBeFalse("a refusal writes nothing");
    }
}

public sealed class UsageHistoryProjectKeyClearPendingHostFactory : UsageHistoryApiHostFactory;

[Collection("IsolatedHost")]
public sealed class UsageHistoryProjectKeyClearPendingEndpointTests(UsageHistoryProjectKeyClearPendingHostFactory factory) : IClassFixture<UsageHistoryProjectKeyClearPendingHostFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UsageHistoryProjectKey_ClearPending_Returns409ClearNotFinished()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        await UsageHistoryClearWeb.GiveBothAndStoreAsync(factory, Ct);
        var month = UsageHistoryClearWeb.MonthFiles(factory).Single();
        await using (new FileStream(month, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            (await client.DeleteAsync(UsageHistoryWeb.Path, Ct)).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        }

        File.Exists(UsageHistoryClearWeb.Marker(factory)).ShouldBeTrue("the failed Clear left its marker");

        var response = await client.PostAsync(UsageHistoryProjectKeyWeb.Path, null, Ct);

        await UsageHistoryClearWeb.ShouldBeConflictWithoutPathAsync(response, factory, "clear-not-finished", Ct);
    }
}
