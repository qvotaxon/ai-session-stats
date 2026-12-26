using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Infrastructure.Security;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

/// <summary>The calls of the tests of <c>PUT /api/v1/usage-history/consent</c> (#555).</summary>
internal static class ConsentPutWeb
{
    public const string Path = UsageHistoryWeb.Path + "/consent";

    public const string History = ConsentKinds.UsageHistory;

    public const string Names = ConsentKinds.AgentNames;

    public static string Record(IsolatedHostFactory factory) => System.IO.Path.Combine(factory.DataRoot, "consents.json");

    public static Task<HttpResponseMessage> PutAsync(HttpClient client, object body, CancellationToken ct) =>
        client.PutAsync(Path, JsonContent.Create(body), ct);

    public static Task<HttpResponseMessage> WithdrawAsync(HttpClient client, string kind, CancellationToken ct) =>
        PutAsync(client, new { kind, action = "withdraw", surface = "settings" }, ct);

    /// <summary>A give or decline that names the text the consent view shows now, as a screen does.</summary>
    public static async Task<HttpResponseMessage> AnswerShownAsync(
        HttpClient client, string kind, string action, CancellationToken ct, params object[] ownSessions)
    {
        using var view = JsonDocument.Parse(await client.GetStringAsync(Path, ct));
        var shown = view.RootElement.GetProperty(kind == History ? "usageHistory" : "agentNames");
        return await PutAsync(
            client,
            new
            {
                kind,
                action,
                textVersion = shown.GetProperty("version").GetInt32(),
                textRevision = shown.GetProperty("revision").GetInt32(),
                textVariant = shown.GetProperty("variant").GetString(),
                textForm = shown.GetProperty("form").GetString(),
                surface = "prompt",
                ownSessions,
            },
            ct);
    }

    public static async Task<JsonElement> ShouldBeOkAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var text = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, text);
        UsageHistoryWeb.ShouldNotBeStored(response);
        using var body = JsonDocument.Parse(text);
        return body.RootElement.GetProperty("deleted").Clone();
    }

    public static string State(IsolatedHostFactory factory, string kind) =>
        ConsentLabels.Of(factory.Services.GetRequiredService<IConsentService>().StateOf(kind));
}

public sealed class UsageHistoryConsentPutRefusedHostFactory : UsageHistoryApiHostFactory;

/// <summary>Requests that are refused on a fresh host, so none of them writes anything.</summary>
[Collection("IsolatedHost")]
public sealed class UsageHistoryConsentPutRefusedTests(UsageHistoryConsentPutRefusedHostFactory factory)
    : IClassFixture<UsageHistoryConsentPutRefusedHostFactory>
{
    private const string Text = "\"textVersion\":1,\"textRevision\":1,\"textVariant\":\"default-folder\",\"textForm\":\"normal\"";
    private const string Give = "{\"kind\":\"usage-history\",\"action\":\"give\",\"surface\":\"prompt\"," + Text;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ConsentPut_WithoutToken_Returns401()
    {
        using var client = await factory.CreateReadyClientAsync(Ct);

        var response = await ConsentPutWeb.WithdrawAsync(client, ConsentPutWeb.History, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        UsageHistoryWeb.ShouldNotBeStored(response);
        File.Exists(ConsentPutWeb.Record(factory)).ShouldBeFalse();
    }

    [Fact]
    public async Task ConsentPut_ForeignOrigin_Returns403()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        client.DefaultRequestHeaders.Add("Origin", "https://example.invalid");

        var response = await ConsentPutWeb.WithdrawAsync(client, ConsentPutWeb.History, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        UsageHistoryWeb.ShouldNotBeStored(response);
        File.Exists(ConsentPutWeb.Record(factory)).ShouldBeFalse();
    }

    [Theory]
    [InlineData("{\"kind\":\"prompt-records\",\"action\":\"withdraw\",\"surface\":\"settings\"}")]
    [InlineData("{\"kind\":\"usage-history\",\"action\":\"delete\",\"surface\":\"settings\"}")]
    [InlineData("{\"kind\":\"usage-history\",\"action\":\"withdraw\",\"surface\":\"cli\"}")]
    [InlineData("{\"kind\":\"usage-history\",\"action\":\"give\",\"surface\":\"prompt\"}")]
    [InlineData("{\"kind\":\"usage-history\",\"action\":\"decline\",\"surface\":\"prompt\",\"textVersion\":1,\"textRevision\":99,\"textVariant\":\"default-folder\",\"textForm\":\"normal\"}")]
    [InlineData(Give + ",\"ownSessions\":[{\"source\":\"other\",\"kind\":\"other-owner\"}]}")]
    [InlineData(Give + ",\"ownSessions\":[{\"source\":\"claude\",\"kind\":\"own\"}]}")]
    [InlineData(Give + ",\"ownSessions\":[null]}")]
    [InlineData("{}")]
    public async Task ConsentPut_BadRequest_Returns400AndWritesNothing(string body)
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);

        var response = await client.PutAsync(ConsentPutWeb.Path, new StringContent(body, Encoding.UTF8, "application/json"), Ct);

        var text = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, text);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        UsageHistoryWeb.ShouldNotBeStored(response);
        File.Exists(ConsentPutWeb.Record(factory)).ShouldBeFalse();
    }

    /// <summary>
    /// A body the framework cannot bind never reaches the handler. Its answer is the framework's validation problem, with an
    /// <c>errors</c> member and no <c>code</c>, sent as <c>application/json</c> because the controller says so.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"kind\":")]
    [InlineData("{\"kind\":1,\"action\":\"withdraw\",\"surface\":\"settings\"}")]
    [InlineData("{\"kind\":\"usage-history\",\"action\":\"give\",\"surface\":\"prompt\",\"textVersion\":\"one\"}")]
    [InlineData("{\"kind\":\"usage-history\",\"action\":\"withdraw\",\"surface\":\"settings\",\"ownSessions\":{}}")]
    public async Task ConsentPut_UnreadableBody_Returns400ValidationProblemAndWritesNothing(string body)
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);

        var response = await client.PutAsync(ConsentPutWeb.Path, new StringContent(body, Encoding.UTF8, "application/json"), Ct);

        var text = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, text);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/json");
        UsageHistoryWeb.ShouldNotBeStored(response);
        using var problem = JsonDocument.Parse(text);
        problem.RootElement.GetProperty("errors").ValueKind.ShouldBe(JsonValueKind.Object);
        text.ShouldNotContain(System.IO.Path.GetFileName(factory.Root));
        File.Exists(ConsentPutWeb.Record(factory)).ShouldBeFalse();
    }

    [Fact]
    public async Task ConsentPut_NotJson_Returns415()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);

        var response = await client.PutAsync(ConsentPutWeb.Path, new StringContent("kind=usage-history", Encoding.UTF8, "text/plain"), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.UnsupportedMediaType);
        UsageHistoryWeb.ShouldNotBeStored(response);
        File.Exists(ConsentPutWeb.Record(factory)).ShouldBeFalse();
    }

    [Fact]
    public async Task ConsentPut_GiveOfAnOldVersion_409TextOutdated()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);

        var response = await ConsentPutWeb.PutAsync(
            client,
            new
            {
                kind = ConsentPutWeb.History,
                action = "give",
                textVersion = 0,
                textRevision = 1,
                textVariant = "default-folder",
                textForm = "normal",
                surface = "prompt",
            },
            Ct);

        await UsageHistoryClearWeb.ShouldBeConflictWithoutPathAsync(response, factory, "text-outdated", Ct);
        File.Exists(ConsentPutWeb.Record(factory)).ShouldBeFalse();
    }

    [Fact]
    public async Task ConsentPut_GiveNamesWithoutHistory_409ConsentRequired()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);

        var response = await ConsentPutWeb.AnswerShownAsync(client, ConsentPutWeb.Names, "give", Ct);

        await UsageHistoryClearWeb.ShouldBeConflictWithoutPathAsync(response, factory, "consent-required", Ct);
        File.Exists(ConsentPutWeb.Record(factory)).ShouldBeFalse();
    }
}

public sealed class UsageHistoryConsentPutLifecycleHostFactory : UsageHistoryApiHostFactory;

[Collection("IsolatedHost")]
public sealed class UsageHistoryConsentPutLifecycleTests(UsageHistoryConsentPutLifecycleHostFactory factory)
    : IClassFixture<UsageHistoryConsentPutLifecycleHostFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ConsentPut_GiveDeclineWhileGivenAndWithdraw_AnswersEach()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);

        var given = await ConsentPutWeb.ShouldBeOkAsync(
            await ConsentPutWeb.AnswerShownAsync(client, ConsentPutWeb.History, "give", Ct), Ct);
        given.ValueKind.ShouldBe(JsonValueKind.Null);
        (await ConsentPutWeb.ShouldBeOkAsync(await ConsentPutWeb.AnswerShownAsync(client, ConsentPutWeb.Names, "give", Ct), Ct))
            .ValueKind.ShouldBe(JsonValueKind.Null);
        await TrendsSeed.StoreAsync(factory, "any-skill", Ct);
        var record = await File.ReadAllBytesAsync(ConsentPutWeb.Record(factory), Ct);

        // A second tab that still shows the question: the decline would stop the storing without the user asking.
        var declined = await ConsentPutWeb.AnswerShownAsync(client, ConsentPutWeb.History, "decline", Ct);

        await UsageHistoryClearWeb.ShouldBeConflictWithoutPathAsync(declined, factory, "already-given", Ct);
        (await File.ReadAllBytesAsync(ConsentPutWeb.Record(factory), Ct)).ShouldBe(record);

        var names = await ConsentPutWeb.ShouldBeOkAsync(await ConsentPutWeb.WithdrawAsync(client, ConsentPutWeb.Names, Ct), Ct);
        names.GetProperty("months").GetInt32().ShouldBe(0);
        names.GetProperty("rows").GetInt32().ShouldBe(0);
        names.GetProperty("bytes").ValueKind.ShouldBe(JsonValueKind.Null);
        names.GetProperty("nameRows").GetInt32().ShouldBe(1);

        var history = await ConsentPutWeb.ShouldBeOkAsync(await ConsentPutWeb.WithdrawAsync(client, ConsentPutWeb.History, Ct), Ct);
        history.GetProperty("months").GetInt32().ShouldBe(1);
        history.GetProperty("rows").GetInt32().ShouldBe(1);
        history.GetProperty("bytes").GetInt64().ShouldBeGreaterThan(0);
        history.GetProperty("nameRows").GetInt32().ShouldBe(0);
        ConsentPutWeb.State(factory, ConsentPutWeb.History).ShouldBe("withdrawn");
        Directory.Exists(UsageHistoryClearWeb.Snapshots(factory)).ShouldBeFalse();
    }
}

public sealed class UsageHistoryConsentPutNamesHostFactory : UsageHistoryApiHostFactory;

[Collection("IsolatedHost")]
public sealed class UsageHistoryConsentPutNamesTests(UsageHistoryConsentPutNamesHostFactory factory)
    : IClassFixture<UsageHistoryConsentPutNamesHostFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ConsentPut_WithdrawNamesWhileHistoryNotGiven_200()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        await ConsentPutWeb.ShouldBeOkAsync(await ConsentPutWeb.AnswerShownAsync(client, ConsentPutWeb.History, "decline", Ct), Ct);

        var deleted = await ConsentPutWeb.ShouldBeOkAsync(await ConsentPutWeb.WithdrawAsync(client, ConsentPutWeb.Names, Ct), Ct);

        deleted.ValueKind.ShouldBe(JsonValueKind.Object);
        ConsentPutWeb.State(factory, ConsentPutWeb.Names).ShouldBe("withdrawn");
    }
}

public sealed class UsageHistoryConsentPutLostRecordHostFactory : UsageHistoryApiHostFactory;

[Collection("IsolatedHost")]
public sealed class UsageHistoryConsentPutLostRecordTests(UsageHistoryConsentPutLostRecordHostFactory factory)
    : IClassFixture<UsageHistoryConsentPutLostRecordHostFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ConsentPut_DeclineAfterLostRecord_DeletesNothing()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        await UsageHistoryClearWeb.GiveBothAndStoreAsync(factory, Ct);
        File.Delete(ConsentPutWeb.Record(factory));
        ConsentPutWeb.State(factory, ConsentPutWeb.History).ShouldBe("record-missing");
        var stored = IsolatedHostFactory.Snapshot(UsageHistoryClearWeb.Snapshots(factory));
        stored.ShouldNotBeEmpty();

        var deleted = await ConsentPutWeb.ShouldBeOkAsync(
            await ConsentPutWeb.AnswerShownAsync(client, ConsentPutWeb.History, "decline", Ct), Ct);

        deleted.ValueKind.ShouldBe(JsonValueKind.Null);
        IsolatedHostFactory.Snapshot(UsageHistoryClearWeb.Snapshots(factory)).ShouldBe(stored);
        ConsentPutWeb.State(factory, ConsentPutWeb.History).ShouldBe("declined");
    }
}

/// <summary>
/// A host that can publish text version 2 of <c>usage-history</c> after a give of version 1. That is the pause in which a decline is
/// accepted (<c>new-text-pending</c>): in a pause where the state is still <c>given</c> a decline is refused, and would prove nothing.
/// Version 2 has no text, so this host can answer the PUT but not the GET.
/// </summary>
public abstract class UsageHistoryNewTextHostFactory : UsageHistoryApiHostFactory
{
    private readonly Dictionary<string, int> versions = new() { [ConsentKinds.UsageHistory] = 1, [ConsentKinds.AgentNames] = 1 };

    public void PublishVersion2() => versions[ConsentKinds.UsageHistory] = 2;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ConsentCatalogue>();
            services.AddSingleton(new ConsentCatalogue(versions));
        });
    }
}

public sealed class UsageHistoryConsentPutPausedDeclineHostFactory : UsageHistoryNewTextHostFactory;

[Collection("IsolatedHost")]
public sealed class UsageHistoryConsentPutPausedDeclineTests(UsageHistoryConsentPutPausedDeclineHostFactory factory)
    : IClassFixture<UsageHistoryConsentPutPausedDeclineHostFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ConsentPut_DeclineInPausedState_DeletesNothing()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        await UsageHistoryClearWeb.GiveBothAndStoreAsync(factory, Ct);
        factory.PublishVersion2();
        ConsentPutWeb.State(factory, ConsentPutWeb.History).ShouldBe("new-text-pending");
        var stored = IsolatedHostFactory.Snapshot(UsageHistoryClearWeb.Snapshots(factory));
        stored.ShouldNotBeEmpty();

        var response = await ConsentPutWeb.PutAsync(
            client,
            new
            {
                kind = ConsentPutWeb.History,
                action = "decline",
                textVersion = 2,
                textRevision = 1,
                textVariant = "configured-folder",
                textForm = "stored-data",
                surface = "prompt",
            },
            Ct);

        (await ConsentPutWeb.ShouldBeOkAsync(response, Ct)).ValueKind.ShouldBe(JsonValueKind.Null);
        IsolatedHostFactory.Snapshot(UsageHistoryClearWeb.Snapshots(factory)).ShouldBe(stored);
        ConsentPutWeb.State(factory, ConsentPutWeb.History).ShouldBe("new-text-declined");
    }
}

public sealed class UsageHistoryConsentPutPausedWithdrawHostFactory : UsageHistoryNewTextHostFactory;

[Collection("IsolatedHost")]
public sealed class UsageHistoryConsentPutPausedWithdrawTests(UsageHistoryConsentPutPausedWithdrawHostFactory factory)
    : IClassFixture<UsageHistoryConsentPutPausedWithdrawHostFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ConsentPut_WithdrawInPausedState_DeletesEverything()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        await UsageHistoryClearWeb.GiveBothAndStoreAsync(factory, Ct);
        File.WriteAllText(UsageHistoryClearWeb.Aside(factory), "{}");
        factory.PublishVersion2();
        ConsentPutWeb.State(factory, ConsentPutWeb.History).ShouldBe("new-text-pending");

        var deleted = await ConsentPutWeb.ShouldBeOkAsync(await ConsentPutWeb.WithdrawAsync(client, ConsentPutWeb.History, Ct), Ct);

        deleted.GetProperty("rows").GetInt32().ShouldBe(1);
        deleted.GetProperty("nameRows").GetInt32().ShouldBe(1);
        Directory.Exists(UsageHistoryClearWeb.Snapshots(factory)).ShouldBeFalse();
        File.Exists(UsageHistoryClearWeb.Aside(factory)).ShouldBeFalse();
    }
}

public sealed class UsageHistoryConsentPutHeldFileHostFactory : UsageHistoryApiHostFactory;

[Collection("IsolatedHost")]
public sealed class UsageHistoryConsentPutHeldFileTests(UsageHistoryConsentPutHeldFileHostFactory factory)
    : IClassFixture<UsageHistoryConsentPutHeldFileHostFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ConsentPut_WithdrawWithAFileHeld_409NotFinishedWithoutPath()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        await UsageHistoryClearWeb.GiveBothAndStoreAsync(factory, Ct);
        var month = UsageHistoryClearWeb.MonthFiles(factory).Single();

        HttpResponseMessage response;
        await using (new FileStream(month, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            response = await ConsentPutWeb.WithdrawAsync(client, ConsentPutWeb.History, Ct);
        }

        await UsageHistoryClearWeb.ShouldBeConflictWithoutPathAsync(response, factory, "withdrawal-not-finished", Ct);
        ConsentPutWeb.State(factory, ConsentPutWeb.History).ShouldBe("withdrawn");
    }
}

/// <summary>Source folders as a test says they are, in place of the check of the real ones. Made-up volume and user only.</summary>
internal sealed class FixedSourceFolders : IFolderFlagsReader, IOwnSessionsFolders
{
    private const string Made = @"\\?\Volume{00000000-0000-0000-0000-000000000001}\Users\example-user\";

    public SourceFolderReading Reading { get; set; } = new(new FolderFlags(false, false, false, false), [], true);

    public void Raise(bool confirmable, bool processUserDiffers = false) => Reading = new(
        new FolderFlags(false, false, false, processUserDiffers) { NeedsOwnSessionsConfirmation = true },
        [
            new RaisedSourceFolder(OwnFolderSource.Claude, OwnFolderResult.OtherOwner, Made + ".claude"),
            new RaisedSourceFolder(OwnFolderSource.Copilot, OwnFolderResult.OtherOwner, confirmable ? Made + ".copilot" : null),
        ],
        confirmable);

    public FolderFlags Read() => Reading.Flags;

    public SourceFolderReading ReadSources() => Reading;
}

public sealed class UsageHistoryConsentPutFolderHostFactory : UsageHistoryApiHostFactory
{
    internal FixedSourceFolders Folders { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IFolderFlagsReader>();
            services.RemoveAll<IOwnSessionsFolders>();
            services.AddSingleton<IFolderFlagsReader>(Folders);
            services.AddSingleton<IOwnSessionsFolders>(Folders);
        });
    }
}

/// <summary>A give while a source folder is raised. Each test says what the folders are; only the confirmed give writes.</summary>
[Collection("IsolatedHost")]
public sealed class UsageHistoryConsentPutFolderTests(UsageHistoryConsentPutFolderHostFactory factory)
    : IClassFixture<UsageHistoryConsentPutFolderHostFactory>
{
    private static readonly object Claude = new { source = "claude", kind = "other-owner" };
    private static readonly object Copilot = new { source = "copilot", kind = "other-owner" };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<HttpResponseMessage> GiveAsync(HttpClient client, params object[] ownSessions) =>
        await ConsentPutWeb.AnswerShownAsync(client, ConsentPutWeb.History, "give", Ct, ownSessions);

    [Fact]
    public async Task ConsentPut_GiveWithAPartialConfirmation_409FolderConfirmationRequired()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        factory.Folders.Raise(confirmable: true);

        var response = await GiveAsync(client, Claude);

        await UsageHistoryClearWeb.ShouldBeConflictWithoutPathAsync(response, factory, "folder-confirmation-required", Ct);
    }

    [Fact]
    public async Task ConsentPut_GiveWithARaisedFolderThatCannotBeChecked_409FolderNotConfirmable()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        factory.Folders.Raise(confirmable: false);

        var response = await GiveAsync(client, Claude, Copilot);

        await UsageHistoryClearWeb.ShouldBeConflictWithoutPathAsync(response, factory, "folder-not-confirmable", Ct);
    }

    [Fact]
    public async Task ConsentPut_GiveWhileProcessUserDiffers_WithoutConfirmation_409()
    {
        using var client = await UsageHistoryWeb.ClientAsync(factory, Ct);
        factory.Folders.Raise(confirmable: true, processUserDiffers: true);

        var response = await GiveAsync(client);

        await UsageHistoryClearWeb.ShouldBeConflictWithoutPathAsync(response, factory, "folder-confirmation-required", Ct);

        // With every raised kind confirmed the same give is accepted, so the 409 above is about the confirmation and nothing else.
        await ConsentPutWeb.ShouldBeOkAsync(await GiveAsync(client, Claude, Copilot), Ct);
        ConsentPutWeb.State(factory, ConsentPutWeb.History).ShouldBe("given");
    }
}

/// <summary>A give through the route sends nothing: only the composed host has every client.</summary>
[Collection("IsolatedHost")]
public sealed class UsageHistoryConsentNoNetworkTests(CountingHostFactory factory) : IClassFixture<CountingHostFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ConsentPut_Give_NoHttpRequest()
    {
        using var client = await factory.CreateReadyClientAsync(Ct);
        client.DefaultRequestHeaders.Add("X-Session-Insights-Token", factory.Services.GetRequiredService<IApiTokenProvider>().Token);

        await ConsentPutWeb.ShouldBeOkAsync(await ConsentPutWeb.AnswerShownAsync(client, ConsentPutWeb.History, "give", Ct), Ct);

        factory.Handler.Requests.ShouldBe(0);
    }
}
