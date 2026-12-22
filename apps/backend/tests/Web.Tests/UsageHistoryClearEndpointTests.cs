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
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

internal static class UsageHistoryClearWeb
{
    public const string AsideName = "consents.unreadable-20261220T101500Z.json";

    public static string Snapshots(UsageHistoryApiHostFactory factory) => Path.Combine(factory.DataRoot, "snapshots");

    public static string Marker(UsageHistoryApiHostFactory factory) => Path.Combine(factory.DataRoot, "snapshots.clear-pending");

    public static string Aside(UsageHistoryApiHostFactory factory) => Path.Combine(factory.DataRoot, AsideName);

    public static async Task GiveBothAndStoreAsync(UsageHistoryApiHostFactory factory, CancellationToken ct)
    {
        await TrendsSeed.GiveAsync(factory, ConsentKinds.UsageHistory, ct);
        await TrendsSeed.GiveAsync(factory, ConsentKinds.AgentNames, ct);
        await TrendsSeed.StoreAsync(factory, "any-skill", ct);
    }

    public static string[] MonthFiles(UsageHistoryApiHostFactory factory) =>
        Directory.Exists(Snapshots(factory)) ? Directory.GetFiles(Snapshots(factory), "*.jsonl") : [];

    public static async Task<JsonDocument> GetAsync(HttpClient client, CancellationToken ct)
    {
        var response = await client.GetAsync(UsageHistoryWeb.Path, ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
    }

    /// <summary>A 409 ProblemDetails with this code, whose text holds no path, no file name and no folder name.</summary>
    public static async Task ShouldBeConflictWithoutPathAsync(HttpResponseMessage response, UsageHistoryApiHostFactory factory, string code, CancellationToken ct)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        UsageHistoryWeb.ShouldNotBeStored(response);
        var text = await response.Content.ReadAsStringAsync(ct);
        using var body = JsonDocument.Parse(text);
        body.RootElement.GetProperty("code").GetString().ShouldBe(code);
        text.ShouldNotContain("jsonl");
        text.ShouldNotContain("snapshots");
        text.ShouldNotContain("consents");
        text.ShouldNotContain(Path.GetFileName(factory.Root));
        text.ShouldNotContain(factory.Root.Replace("\\", "\\\\", StringComparison.Ordinal));
    }
}

public sealed class UsageHistoryClearsHostFactory : UsageHistoryApiHostFactory;

[Collection("IsolatedHost")]
public sealed class UsageHistoryClearsEndpointTests(UsageHistoryClearsHostFactory factory) : IClassFixture<UsageHistoryClearsHostFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UsageHistoryDelete_ClearsAsDefined_KeepsSaltClearedAndAsideFiles()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        await UsageHistoryClearWeb.GiveBothAndStoreAsync(factory, Ct);
        File.WriteAllText(UsageHistoryClearWeb.Aside(factory), "{}");
        UsageHistoryClearWeb.MonthFiles(factory).ShouldNotBeEmpty("a month file should be stored");
        File.Exists(Path.Combine(UsageHistoryClearWeb.Snapshots(factory), "salt.json")).ShouldBeTrue();

        var response = await client.DeleteAsync(UsageHistoryWeb.Path, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        UsageHistoryWeb.ShouldNotBeStored(response);
        using var answer = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        answer.RootElement.GetProperty("result").GetString().ShouldBe("done");
        UsageHistoryClearWeb.MonthFiles(factory).ShouldBeEmpty();
        File.Exists(Path.Combine(UsageHistoryClearWeb.Snapshots(factory), "index.json")).ShouldBeFalse();
        File.Exists(Path.Combine(UsageHistoryClearWeb.Snapshots(factory), "salt.json")).ShouldBeTrue("the salt is kept");
        File.Exists(Path.Combine(UsageHistoryClearWeb.Snapshots(factory), "cleared.json")).ShouldBeTrue("the Clear time is kept");
        File.Exists(UsageHistoryClearWeb.Aside(factory)).ShouldBeTrue("a Clear keeps the aside consent files");
        File.Exists(UsageHistoryClearWeb.Marker(factory)).ShouldBeFalse();
        using var after = await UsageHistoryClearWeb.GetAsync(client, Ct);
        after.RootElement.GetProperty("summary").GetProperty("rows").GetInt32().ShouldBe(0);
        var clear = after.RootElement.GetProperty("actions").GetProperty("clear");
        clear.GetProperty("available").GetBoolean().ShouldBeTrue("while the latest answer is a give, a Clear still has an effect");
    }
}

public sealed class UsageHistoryNothingStoredHostFactory : UsageHistoryApiHostFactory;

[Collection("IsolatedHost")]
public sealed class UsageHistoryNothingStoredEndpointTests(UsageHistoryNothingStoredHostFactory factory) : IClassFixture<UsageHistoryNothingStoredHostFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UsageHistoryDelete_NothingStored_Returns200NothingToClear()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        Directory.Exists(UsageHistoryClearWeb.Snapshots(factory)).ShouldBeFalse();
        using (var before = await UsageHistoryClearWeb.GetAsync(client, Ct))
        {
            var clear = before.RootElement.GetProperty("actions").GetProperty("clear");
            clear.GetProperty("available").GetBoolean().ShouldBeFalse();
            clear.GetProperty("reason").GetString().ShouldBe("nothing-to-clear");
        }

        var response = await client.DeleteAsync(UsageHistoryWeb.Path, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var answer = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        answer.RootElement.GetProperty("result").GetString().ShouldBe("nothing-to-clear");
        Directory.Exists(UsageHistoryClearWeb.Snapshots(factory)).ShouldBeFalse("nothing to clear writes nothing");
    }
}

public sealed class UsageHistoryFileHeldDeleteHostFactory : UsageHistoryApiHostFactory;

[Collection("IsolatedHost")]
public sealed class UsageHistoryFileHeldDeleteEndpointTests(UsageHistoryFileHeldDeleteHostFactory factory) : IClassFixture<UsageHistoryFileHeldDeleteHostFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UsageHistoryDelete_FileHeld_Returns409NotFinishedWithoutPath()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        await UsageHistoryClearWeb.GiveBothAndStoreAsync(factory, Ct);
        var month = UsageHistoryClearWeb.MonthFiles(factory).Single();

        HttpResponseMessage response;
        await using (new FileStream(month, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            response = await client.DeleteAsync(UsageHistoryWeb.Path, Ct);
            File.Exists(UsageHistoryClearWeb.Marker(factory)).ShouldBeTrue("the Clear began, so its marker stays");
        }

        await UsageHistoryClearWeb.ShouldBeConflictWithoutPathAsync(response, factory, "clear-not-finished", Ct);
    }
}

public sealed class UsageHistoryClearPendingGetHostFactory : UsageHistoryApiHostFactory;

[Collection("IsolatedHost")]
public sealed class UsageHistoryClearPendingGetEndpointTests(UsageHistoryClearPendingGetHostFactory factory) : IClassFixture<UsageHistoryClearPendingGetHostFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UsageHistoryGet_ClearPending_BodyHoldsNoFiguresOrNames()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        await UsageHistoryClearWeb.GiveBothAndStoreAsync(factory, Ct);
        File.WriteAllText(UsageHistoryClearWeb.Aside(factory), "{}");
        var month = UsageHistoryClearWeb.MonthFiles(factory).Single();
        await using (new FileStream(month, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var failed = await client.DeleteAsync(UsageHistoryWeb.Path, Ct);
            failed.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        }

        File.Exists(UsageHistoryClearWeb.Marker(factory)).ShouldBeTrue("the failed Clear left its marker");

        var response = await client.GetAsync(UsageHistoryWeb.Path, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var text = await response.Content.ReadAsStringAsync(Ct);
        using var body = JsonDocument.Parse(text);
        var root = body.RootElement;
        root.GetProperty("clearPending").GetBoolean().ShouldBeTrue();
        root.GetProperty("storeUnreadable").GetBoolean().ShouldBeFalse();
        root.GetProperty("summary").ValueKind.ShouldBe(JsonValueKind.Null);
        root.GetProperty("asideConsentFiles").ValueKind.ShouldBe(JsonValueKind.Null);
        root.TryGetProperty("heldSessions", out _).ShouldBeFalse();
        text.ShouldNotContain(UsageHistoryClearWeb.AsideName);
        text.ShouldNotContain("any-skill");
        root.GetProperty("dataFolder").GetString().ShouldNotBeNullOrEmpty();
        var actions = root.GetProperty("actions");
        actions.GetProperty("newProjectKey").GetProperty("reason").GetString().ShouldBe("clear-not-finished");
        actions.GetProperty("clear").GetProperty("available").GetBoolean().ShouldBeTrue();
    }
}

public sealed class UsageHistoryWithdrawalNotFinishedHostFactory : UsageHistoryApiHostFactory;

[Collection("IsolatedHost")]
public sealed class UsageHistoryWithdrawalNotFinishedEndpointTests(UsageHistoryWithdrawalNotFinishedHostFactory factory) : IClassFixture<UsageHistoryWithdrawalNotFinishedHostFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UsageHistoryDelete_WithdrawalNotFinished_Returns409WithdrawalNotFinished()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        await UsageHistoryClearWeb.GiveBothAndStoreAsync(factory, Ct);
        var consent = factory.Services.GetRequiredService<IConsentService>();
        var month = UsageHistoryClearWeb.MonthFiles(factory).Single();

        HttpResponseMessage response;
        await using (new FileStream(month, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            // The withdrawal is written first and its deletes then fail on the held file: the IOException escapes.
            await Should.ThrowAsync<IOException>(async () => await consent.WithdrawAsync(ConsentKinds.UsageHistory, ConsentSurface.Settings, Ct));
            using (var before = await UsageHistoryClearWeb.GetAsync(client, Ct))
            {
                before.RootElement.GetProperty("usageHistory").GetString().ShouldBe("withdrawn");
                before.RootElement.GetProperty("clearPending").GetBoolean().ShouldBeFalse();
            }

            File.Exists(month).ShouldBeTrue("the held month file is still there");
            response = await client.DeleteAsync(UsageHistoryWeb.Path, Ct);
        }

        await UsageHistoryClearWeb.ShouldBeConflictWithoutPathAsync(response, factory, "withdrawal-not-finished", Ct);
    }
}

public sealed class UsageHistoryWithdrawalFinishedHostFactory : UsageHistoryApiHostFactory;

[Collection("IsolatedHost")]
public sealed class UsageHistoryWithdrawalFinishedEndpointTests(UsageHistoryWithdrawalFinishedHostFactory factory) : IClassFixture<UsageHistoryWithdrawalFinishedHostFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // D10: a Clear that finishes a recorded withdrawal (branch (a) of the Clear) also deletes the aside consent files and the salt.
    [Fact]
    public async Task UsageHistoryDelete_WithdrawalFinished_Returns200AndDeletesHistoryAndAsideFiles()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        await UsageHistoryClearWeb.GiveBothAndStoreAsync(factory, Ct);
        File.WriteAllText(UsageHistoryClearWeb.Aside(factory), "{}");
        var consent = factory.Services.GetRequiredService<IConsentService>();
        var month = UsageHistoryClearWeb.MonthFiles(factory).Single();
        await using (new FileStream(month, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await Should.ThrowAsync<IOException>(async () => await consent.WithdrawAsync(ConsentKinds.UsageHistory, ConsentSurface.Settings, Ct));
        }

        File.Exists(month).ShouldBeTrue("the withdrawal did not finish");
        File.Exists(UsageHistoryClearWeb.Aside(factory)).ShouldBeTrue("the aside file is deleted after the history");
        using (var before = await UsageHistoryClearWeb.GetAsync(client, Ct))
        {
            before.RootElement.GetProperty("actions").GetProperty("clear").GetProperty("available").GetBoolean().ShouldBeTrue();
        }

        var response = await client.DeleteAsync(UsageHistoryWeb.Path, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var answer = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        answer.RootElement.GetProperty("result").GetString().ShouldBe("done");
        Directory.Exists(UsageHistoryClearWeb.Snapshots(factory)).ShouldBeFalse("the withdrawal deletes the whole folder, salt included");
        File.Exists(UsageHistoryClearWeb.Aside(factory)).ShouldBeFalse("the withdrawal deletes the aside consent files");
        using var after = await UsageHistoryClearWeb.GetAsync(client, Ct);
        after.RootElement.GetProperty("actions").GetProperty("clear").GetProperty("available").GetBoolean().ShouldBeFalse();
    }
}
