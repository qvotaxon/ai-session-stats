using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Consent.ConsentFixture;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>
/// The export holds the consent answers as written, <c>folderConfirmation</c> included, and never the key of those hashes or the
/// salt (issue #554, issue #657; ADR-0008). Over the real consent layer and store on a mock file system.
/// </summary>
public sealed class UsageHistoryExportFolderConfirmationTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private static readonly string H1 = new('a', 64);
    private static readonly string H2 = new('b', 64);
    private const string KeySentinel = "KEY-SENTINEL-do-not-export-0123456789";

    private static string Folder(string source, string kind, string hash) =>
        "{\"source\":\"" + source + "\",\"kind\":\"" + kind + "\",\"hash\":\"" + hash + "\"}";

    [Fact]
    public async Task Export_FolderConfirmationHashes_KeyAndSaltAbsent()
    {
        var f = new ConsentFixture();

        // (1) The salt first, with no consent answer: a give through the service after the seed would append a newer give without the field.
        await f.Rows.GrantAsync();
        // (2) The key of the hashes, as #657 keeps it, in the data root.
        f.WriteRoot("folder-confirmation.key", KeySentinel);
        // (3) Last: a raw record whose latest usage-history give carries the exact shape of #657.
        var confirmation = "\"folderConfirmation\":{\"folders\":[" + Folder("claude", "other-owner", H1) + "," + Folder("copilot", "not-local", H2) + "]}";
        f.Seed(Kind(ConsentKinds.UsageHistory, AnswerWith("give", 1, 1, confirmation)));

        var salt = JsonNode.Parse(f.Fs.File.ReadAllText(f.Rows.SaltPath))!.AsObject()
            .Single(p => string.Equals(p.Key, "salt", System.StringComparison.OrdinalIgnoreCase)).Value!.GetValue<string>();
        salt.ShouldNotBeNullOrEmpty();
        f.Fs.File.Exists(f.Rows.SaltPath).ShouldBeTrue("the salt exists");
        f.Fs.File.Exists(f.Fs.Path.Combine(f.Root, "folder-confirmation.key")).ShouldBeTrue("the key exists in the data root");
        f.Store.Load().Health.ShouldBe(ConsentFileHealth.Ok, "the record reads");
        ConsentRecord.Parse(f.Store.Load().Root).Answers(ConsentKinds.UsageHistory).Last().FolderConfirmation!.Folders.Select(x => x.Hash)
            .ShouldBe([H1, H2], "the latest give holds both hashes");

        var export = await f.NewExport().BuildAsync(Ct);

        export["consents"].ShouldNotBeNull();
        var answers = export["consents"]!["kinds"]![ConsentKinds.UsageHistory]!["answers"]!.AsArray();
        answers.Last()!["folderConfirmation"].ShouldNotBeNull("the export holds the answer as written, folderConfirmation included");
        answers.Last()!["folderConfirmation"]!["folders"]!.AsArray().Select(x => (string)x!["hash"]!).ShouldBe([H1, H2]);
        var text = export.ToJsonString();
        text.ShouldNotContain(KeySentinel);
        text.ShouldNotContain(salt);
    }
}
