using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

internal static class UsageHistoryExportWeb
{
    public const string Path = UsageHistoryWeb.Path + "/export";

    /// <summary>Stores one row for a day through the real store, as the writer would; the session id is the sentinel to look for in the copy.</summary>
    public static async Task StoreRowAsync(IsolatedHostFactory factory, DateOnly day, string sessionId, CancellationToken ct)
    {
        var store = factory.Services.GetRequiredService<ISnapshotStore>();
        var ids = factory.Services.GetRequiredService<IContributionIdBuilder>();
        var hasher = (await store.GetProjectHasherAsync(ct)).ShouldNotBeNull();
        var fileKey = ids.FileKey(null);
        var row = new ContributionRecord
        {
            ContributionId = ids.ForSlice("claude", sessionId, fileKey, day, "m1"),
            Source = "claude",
            SessionId = sessionId,
            Day = day,
            Model = "m1",
            InputTokens = 5,
            ProjectHash = hasher.Hash("C:/work/app"),
            SaltId = hasher.SaltId,
            ReadKind = ReadKind.Complete,
            SchemaVersion = 1,
            FileKey = fileKey,
        };
        var written = await store.UpsertAsync(
            [row],
            [],
            [new SessionRead("claude", sessionId, false, [new FileRead(fileKey, ReadKind.Complete)])],
            DateTimeOffset.UtcNow,
            ct);
        written.Result.ShouldBe(SnapshotStoreResult.Written);
    }

    public static string SaltValue(IsolatedHostFactory factory) =>
        JsonNode.Parse(File.ReadAllText(System.IO.Path.Combine(factory.DataRoot, "snapshots", "salt.json")))!.AsObject()
            .Single(p => string.Equals(p.Key, "salt", StringComparison.OrdinalIgnoreCase)).Value!.GetValue<string>();

    public static async Task<JsonArray> RowsAsync(HttpResponseMessage response, CancellationToken ct) =>
        JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!["rows"]!.AsArray();
}

/// <summary>The export download on a fresh host: the checks that need no stored data (#554).</summary>
[Collection("IsolatedHost")]
public sealed class UsageHistoryExportAccessEndpointTests(UsageHistoryReadHostFactory factory) : IClassFixture<UsageHistoryReadHostFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Green on the first run, like the GET pair of the read endpoint: the global token and Origin checks answer before routing (M44, M45).
    [Fact]
    public async Task UsageHistoryExport_WithoutToken_Returns401()
    {
        using var client = await factory.CreateReadyClientAsync(Ct);

        var response = await client.GetAsync(UsageHistoryExportWeb.Path, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
    }

    [Fact]
    public async Task UsageHistoryExport_ForeignOrigin_Returns403()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        client.DefaultRequestHeaders.Add("Origin", "https://example.invalid");

        var response = await client.GetAsync(UsageHistoryExportWeb.Path, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
    }

    [Theory]
    [InlineData("answered")]
    [InlineData("no-token")]
    [InlineData("foreign-origin")]
    public async Task UsageHistoryExport_SetNoStore(string case_)
    {
        using var client = case_ == "no-token" ? await factory.CreateReadyClientAsync(Ct) : await UsageHistoryWeb.ClientAsync(factory, Ct);
        if (case_ == "foreign-origin")
        {
            client.DefaultRequestHeaders.Add("Origin", "https://example.invalid");
        }

        var response = await client.GetAsync(UsageHistoryExportWeb.Path, Ct);

        response.StatusCode.ShouldBe(case_ switch
        {
            "no-token" => HttpStatusCode.Unauthorized,
            "foreign-origin" => HttpStatusCode.Forbidden,
            _ => HttpStatusCode.OK,
        });
        UsageHistoryWeb.ShouldNotBeStored(response);
    }

    [Fact]
    public async Task UsageHistoryExport_NothingAsked_Returns200EmptyCopy()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);

        var response = await client.GetAsync(UsageHistoryExportWeb.Path, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await UsageHistoryExportWeb.RowsAsync(response, Ct)).Count.ShouldBe(0);
    }
}

public sealed class UsageHistoryExportAttachmentHostFactory : UsageHistoryApiHostFactory;

[Collection("IsolatedHost")]
public sealed class UsageHistoryExportAttachmentEndpointTests(UsageHistoryExportAttachmentHostFactory factory) : IClassFixture<UsageHistoryExportAttachmentHostFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UsageHistoryExport_Returns200JsonAttachment()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        await UsageHistoryClearWeb.GiveBothAndStoreAsync(factory, Ct);
        var clock = factory.Services.GetRequiredService<TimeProvider>();
        var before = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var salt = UsageHistoryExportWeb.SaltValue(factory);

        var response = await client.GetAsync(UsageHistoryExportWeb.Path, Ct);

        var after = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/json");
        UsageHistoryWeb.ShouldNotBeStored(response);
        // Not the exact header string: the framework may add a filename* part (assumption A3).
        var disposition = response.Content.Headers.ContentDisposition.ShouldNotBeNull();
        disposition.DispositionType.ShouldBe("attachment");
        var name = disposition.FileNameStar ?? disposition.FileName;
        new[] { before, after }.Select(day => "usage-history-export-" + day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + ".json")
            .ShouldContain(name!.Trim('"'));

        var text = await response.Content.ReadAsStringAsync(Ct);
        using var body = JsonDocument.Parse(text);
        body.RootElement.GetProperty("rows").GetArrayLength().ShouldBeGreaterThan(0);
        body.RootElement.GetProperty("consents").ValueKind.ShouldBe(JsonValueKind.Object);
        text.ShouldContain("\n", Case.Sensitive, "the copy is indented");
        text.ShouldNotContain(salt, Case.Sensitive, "the salt is never exported");
        text.ShouldNotContain(factory.Root.Replace("\\", "\\\\", StringComparison.Ordinal));
        text.ShouldNotContain(factory.DataRoot.Replace("\\", "\\\\", StringComparison.Ordinal));
    }
}

public sealed class UsageHistoryExportClearPendingHostFactory : UsageHistoryApiHostFactory;

[Collection("IsolatedHost")]
public sealed class UsageHistoryExportClearPendingEndpointTests(UsageHistoryExportClearPendingHostFactory factory) : IClassFixture<UsageHistoryExportClearPendingHostFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UsageHistoryExport_ClearPending_Returns200WithRows()
    {
        const string November = "session-in-november";
        const string December = "session-in-december";
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        await TrendsSeed.GiveAsync(factory, SessionInsights.Application.Snapshots.ConsentKinds.UsageHistory, Ct);
        await UsageHistoryExportWeb.StoreRowAsync(factory, new DateOnly(2026, 11, 30), November, Ct);
        await UsageHistoryExportWeb.StoreRowAsync(factory, new DateOnly(2026, 12, 1), December, Ct);
        var months = UsageHistoryClearWeb.MonthFiles(factory);
        months.Length.ShouldBe(2, "rows in two months");
        var held = months.Single(file => File.ReadAllText(file).Contains(December, StringComparison.Ordinal));

        await using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var failed = await client.DeleteAsync(UsageHistoryWeb.Path, Ct);
            failed.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        }

        File.Exists(UsageHistoryClearWeb.Marker(factory)).ShouldBeTrue("the failed Clear left its marker");

        var response = await client.GetAsync(UsageHistoryExportWeb.Path, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var rows = await UsageHistoryExportWeb.RowsAsync(response, Ct);
        rows.Select(row => (string)row!["sessionId"]!).ShouldContain(December, "a Clear that is not finished still holds the user's data");
    }
}

public sealed class UsageHistoryExportMonthHeldHostFactory : UsageHistoryApiHostFactory;

[Collection("IsolatedHost")]
public sealed class UsageHistoryExportMonthHeldEndpointTests(UsageHistoryExportMonthHeldHostFactory factory) : IClassFixture<UsageHistoryExportMonthHeldHostFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UsageHistoryExport_MonthFileHeld_Returns409ExportFailedWithoutPath()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        await UsageHistoryClearWeb.GiveBothAndStoreAsync(factory, Ct);
        var month = UsageHistoryClearWeb.MonthFiles(factory).Single();

        HttpResponseMessage response;
        await using (new FileStream(month, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            response = await client.GetAsync(UsageHistoryExportWeb.Path, Ct);
        }

        await UsageHistoryClearWeb.ShouldBeConflictWithoutPathAsync(response, factory, "export-failed", Ct);
    }
}

public sealed class UsageHistoryIndexCorruptedHostFactory : UsageHistoryApiHostFactory;

[Collection("IsolatedHost")]
public sealed class UsageHistoryIndexCorruptedEndpointTests(UsageHistoryIndexCorruptedHostFactory factory) : IClassFixture<UsageHistoryIndexCorruptedHostFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UsageHistory_IndexCorrupted_ReadExportAndClearStayAvailable()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        await UsageHistoryClearWeb.GiveBothAndStoreAsync(factory, Ct);
        var index = System.IO.Path.Combine(UsageHistoryClearWeb.Snapshots(factory), SessionInsights.Infrastructure.Snapshots.SnapshotFiles.IndexFileName);
        File.Exists(index).ShouldBeTrue("the month index exists");
        File.WriteAllText(index, "this is not json");

        using (var read = await UsageHistoryClearWeb.GetAsync(client, Ct))
        {
            read.RootElement.GetProperty("storeUnreadable").GetBoolean().ShouldBeTrue("the corrupted index makes the store unreadable");
            read.RootElement.GetProperty("summary").GetProperty("rows").GetInt32().ShouldBeGreaterThan(0);
            read.RootElement.GetProperty("actions").GetProperty("clear").GetProperty("available").GetBoolean().ShouldBeTrue();
        }

        var export = await client.GetAsync(UsageHistoryExportWeb.Path, Ct);
        export.StatusCode.ShouldBe(HttpStatusCode.OK, "the owner decided that the export stays available while a store file cannot be read");

        var clear = await client.DeleteAsync(UsageHistoryWeb.Path, Ct);

        clear.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var answer = JsonDocument.Parse(await clear.Content.ReadAsStringAsync(Ct));
        answer.RootElement.GetProperty("result").GetString().ShouldBe("done");
    }
}
