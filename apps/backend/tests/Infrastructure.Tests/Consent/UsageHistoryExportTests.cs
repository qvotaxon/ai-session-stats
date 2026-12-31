using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Tests.Snapshots;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Consent.ConsentFixture;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>
/// The user's export of the usage history (issue #553, ADR-0021 decision 8) over the real consent layer and store on a mock file system.
/// Every export is composed on the store instance that <see cref="ConsentFixture.Service"/> and <see cref="ConsentFixture.NewClear"/> use,
/// never on <c>Fx.Rows.Store</c>, because the in-process gate is one per store instance.
/// </summary>
public sealed class UsageHistoryExportTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly ContributionIdBuilder Ids = new();

    private static Task<ContributionRecord[]> SeededAsync(ConsentFixture f) => SeedAsync(f, withNames: true);

    private static ContributionRecord CopilotSlice(ConsentFixture f, DateOnly day, string? model, string session = "c1")
    {
        var fileKey = Ids.FileKey("events.jsonl");
        return new ContributionRecord
        {
            ContributionId = Ids.ForSlice("copilot", session, fileKey, day, model),
            Source = "copilot",
            SessionId = session,
            Day = day,
            Model = model,
            OutputTokens = 7,
            ProjectHash = f.Rows.Hasher.Hash("C:/Projects/App"),
            SaltId = f.Rows.Hasher.SaltId,
            ReadKind = ReadKind.Complete,
            SchemaVersion = 1,
            FileKey = fileKey,
        };
    }

    /// <summary>
    /// A main slice, a modelless slice, a subagent-file slice and a session total for Claude and Copilot, in two months, with name rows for
    /// two of the slices when asked. Written through the store that the consent service uses.
    /// </summary>
    private static async Task<ContributionRecord[]> SeedAsync(ConsentFixture f, bool withNames)
    {
        await f.Rows.RefreshHasherAsync();
        var main = f.Rows.Slice("main.jsonl", StoreFixture.Day(12, 1));
        ContributionRecord[] rows =
        [
            main,
            f.Rows.Slice("main.jsonl", StoreFixture.Day(12, 1), model: null, tokens: 3),
            f.Rows.Slice("agent-a1.jsonl", StoreFixture.Day(12, 2), tokens: 5),
            f.Rows.Slice("main.jsonl", StoreFixture.Day(11, 30), tokens: 11, session: "s2"),
            CopilotSlice(f, StoreFixture.Day(12, 3), "gpt-x"),
            CopilotSlice(f, StoreFixture.Day(12, 3), null),
            f.Rows.Total(SessionTotalKinds.Model("gpt-x"), StoreFixture.Day(12, 3), tokens: 4),
        ];
        NameRecord[] names = withNames
            ? [new NameRecord(main.ContributionId, NameKinds.Skill, "review", 2), new NameRecord(rows[4].ContributionId, NameKinds.Plugin, "helper", 1)]
            : [];
        var result = await Task.Run(() => f.Snapshots.UpsertAsync(rows, names, StoreFixture.SessionsOf(rows), StoreFixture.Built, Ct));
        result.Result.ShouldBe(SnapshotStoreResult.Written, "the rows are stored before the export is made");
        return rows;
    }

    private static List<JsonNode> LinesOf(ConsentFixture f, string folder) =>
        f.Fs.Directory.Exists(folder)
            ? [.. f.Fs.Directory.GetFiles(folder, "*.jsonl").SelectMany(file => f.Fs.File.ReadAllLines(file)).Select(line => JsonNode.Parse(line)!)]
            : [];

    private static List<JsonNode> Items(JsonObject export, string field) => [.. export[field]!.AsArray().Select(n => n!)];

    private static void ShouldHoldSameObjects(List<JsonNode> actual, List<JsonNode> expected, string what)
    {
        actual.Count.ShouldBe(expected.Count, what + ": same number of objects");
        foreach (var item in expected)
        {
            actual.Any(a => JsonNode.DeepEquals(a, item)).ShouldBeTrue(what + ": " + item.ToJsonString() + " is missing");
        }
    }

    [Fact]
    public async Task Export_HoldsWhatIsOnDisk()
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        await SeededAsync(f);
        var onDiskRows = LinesOf(f, f.Folder);
        var onDiskNames = LinesOf(f, f.Rows.NamesFolder);
        f.Fs.Directory.GetFiles(f.Folder, "*.jsonl").Length.ShouldBe(2, "two month files");
        onDiskRows.Count.ShouldBe(7);
        onDiskNames.Count.ShouldBe(2);

        var export = await f.NewExport().BuildAsync(Ct);

        ShouldHoldSameObjects(Items(export, "rows"), onDiskRows, "rows");
        ShouldHoldSameObjects(Items(export, "nameRows"), onDiskNames, "name rows");
        Items(export, "rows").Select(r => ((string)r["day"]!, (string)r["contributionId"]!))
            .ShouldBe(Items(export, "rows").Select(r => ((string)r["day"]!, (string)r["contributionId"]!)).OrderBy(k => k.Item1, StringComparer.Ordinal).ThenBy(k => k.Item2, StringComparer.Ordinal), "rows are ordered by day, then contribution id");
        Items(export, "nameRows").Select(r => ((string)r["contributionId"]!, (string)r["kind"]!, (string)r["name"]!))
            .ShouldBe(Items(export, "nameRows").Select(r => ((string)r["contributionId"]!, (string)r["kind"]!, (string)r["name"]!)).OrderBy(k => k.Item1, StringComparer.Ordinal).ThenBy(k => k.Item2, StringComparer.Ordinal).ThenBy(k => k.Item3, StringComparer.Ordinal), "name rows are ordered");
        Items(export, "rows").Any(r => r["model"] is null).ShouldBeTrue("a modelless slice is exported");
        Items(export, "rows").Any(r => (string?)r["sessionTotalKind"] == SessionTotalKinds.Model("gpt-x")).ShouldBeTrue("a session total is exported");

        // The control: a fixture with nothing stored exports empty arrays.
        var empty = await new ConsentFixture().NewExport().BuildAsync(Ct);
        Items(empty, "rows").ShouldBeEmpty();
        Items(empty, "nameRows").ShouldBeEmpty();
    }

    [Fact]
    public async Task Export_ConsentsMissingRowsHeld_IncludesRows()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        await SeededAsync(f);
        f.Fs.File.Delete(f.ConsentsPath);
        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.RecordMissing);
        var onDisk = LinesOf(f, f.Folder);
        onDisk.Count.ShouldBe(7);

        var export = await f.NewExport().BuildAsync(Ct);

        ShouldHoldSameObjects(Items(export, "rows"), onDisk, "rows");
        export["consents"].ShouldBeNull();
    }

    [Theory]
    [InlineData("record-deleted")]
    [InlineData("record-unreadable")]
    [InlineData("names-given")]
    public async Task Export_NamesHeldWithoutCurrentConsent_Included(string state)
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        await SeededAsync(f);
        switch (state)
        {
            case "record-deleted":
                f.Fs.File.Delete(f.ConsentsPath);
                break;
            case "record-unreadable":
                f.Fs.File.WriteAllText(f.ConsentsPath, "not json");
                break;
            default:
                break;
        }

        var names = LinesOf(f, f.Rows.NamesFolder);
        names.Count.ShouldBe(2, "the name files exist");
        f.Gate.IsGiven(ConsentKinds.AgentNames).ShouldBe(state == "names-given", "names consent: given only in the control row");

        var export = await f.NewExport().BuildAsync(Ct);

        ShouldHoldSameObjects(Items(export, "nameRows"), names, "name rows");
    }

    [Fact]
    public async Task Export_JournalPresent_HoldsOverlaidRows()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        await f.Rows.RefreshHasherAsync();
        var first = f.Rows.Slice("main.jsonl", StoreFixture.Day(12, 1), tokens: 10);
        await f.UpsertAsync(first);
        var changed = f.Rows.Slice("main.jsonl", StoreFixture.Day(12, 1), tokens: 99);
        changed.ContributionId.ShouldBe(first.ContributionId);
        var monthPath = f.Rows.MonthPath("2026-12");
        f.Rows.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination == monthPath)
            {
                throw new IOException("Killed before the month file moved.");
            }
        };
        await Should.ThrowAsync<IOException>(() => f.UpsertAsync(changed));
        f.Rows.Hooked.BeforeMove = null;
        f.Fs.File.Exists(f.Rows.JournalPath).ShouldBeTrue("the write stopped after the journal");
        f.Rows.Stored("2026-12").Single().InputTokens.ShouldBe(10, "the month file still holds the old value");

        var export = await f.NewExport().BuildAsync(Ct);

        var row = Items(export, "rows").ShouldHaveSingleItem();
        ((long)row["inputTokens"]!).ShouldBe(99, "the journal's after-image is laid over the month file");
    }

    [Theory]
    [InlineData("salt-missing", SnapshotStoreResult.SaltMissing)]
    [InlineData("salt-unreadable", SnapshotStoreResult.SaltUnreadable)]
    [InlineData("new-text-pending", SnapshotStoreResult.NoConsent)]
    [InlineData("new-text-declined", SnapshotStoreResult.NoConsent)]
    public async Task Export_InPausedState_Works(string state, SnapshotStoreResult pause)
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        await SeededAsync(f);
        await f.Rows.RefreshHasherAsync();
        var another = f.Rows.Slice("main.jsonl", StoreFixture.Day(12, 9), session: "s9");
        var stored = LinesOf(f, f.Folder);
        stored.Count.ShouldBe(7);
        switch (state)
        {
            case "salt-missing":
                f.Fs.File.Delete(f.Rows.SaltPath);
                break;
            case "salt-unreadable":
                f.Fs.File.WriteAllText(f.Rows.SaltPath, "{");
                break;
            case "new-text-pending":
                f.Versions[ConsentKinds.UsageHistory] = 2;
                break;
            case "new-text-declined":
                f.Versions[ConsentKinds.UsageHistory] = 2;
                (await f.Service.DeclineAsync(ConsentKinds.UsageHistory, Ct)).ShouldBeDone();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(state), state, null);
        }

        (await f.UpsertAsync(another)).ShouldBe(pause, "an upsert in this state is refused");

        var export = await f.NewExport().BuildAsync(Ct);

        ShouldHoldSameObjects(Items(export, "rows"), stored, "rows");
    }

    private static JsonNode Parsed(string text) => JsonNode.Parse(text)!;

    // Made up. It holds a + and a /, which many random salts do not, and JSON writes the + as an escape.
    private const string SaltThatJsonEscapes = "bWFkZS11cCB0ZXN0IHNhbHQsIG5vIHJl+/+/ZmFrZSE=";

    private static string LongestPlainPartOf(string salt) =>
        System.Text.RegularExpressions.Regex.Matches(salt, "[A-Za-z0-9]+").Select(m => m.Value).MaxBy(s => s.Length)!;

    private static void UseSaltThatJsonEscapes(ConsentFixture f)
    {
        var file = Parsed(f.Fs.File.ReadAllText(f.Rows.SaltPath));
        file["salt"] = SaltThatJsonEscapes;
        f.Fs.File.WriteAllText(f.Rows.SaltPath, file.ToJsonString());
    }

    /// <summary>Every name and every text in the document, decoded, so that an escape in the serialised form hides nothing.</summary>
    private static IEnumerable<string> StringsIn(JsonNode? node) => node switch
    {
        JsonObject item => item.SelectMany(field => StringsIn(field.Value).Prepend(field.Key)),
        JsonArray items => items.SelectMany(StringsIn),
        JsonValue value when value.TryGetValue<string>(out var text) => [text],
        _ => [],
    };

    [Fact]
    public async Task Export_WithALeakedSaltThatJsonEscapes_IsCaught()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        await SeededAsync(f);
        var export = await f.NewExport().BuildAsync(Ct);
        StringsIn(export).ShouldNotContain(text => text.Contains(SaltThatJsonEscapes, StringComparison.Ordinal));

        Items(export, "rows")[0]["leak"] = "x" + SaltThatJsonEscapes;

        StringsIn(export).ShouldContain(text => text.Contains(SaltThatJsonEscapes, StringComparison.Ordinal));
        // Why the checks do not search the serialised text: the same leak is not found there.
        export.ToJsonString().ShouldNotContain(SaltThatJsonEscapes, Case.Sensitive);
    }

    private static JsonNode FileEntry(JsonObject export, string field, string name) =>
        Items(export, field).FirstOrDefault(item => (string?)item["name"] == name).ShouldNotBeNull(field + " lists " + name);

    [Fact]
    public async Task Export_HoldsConsentAnswersAndClearedAt()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        (await f.Service.DeclineAsync(ConsentKinds.AgentNames, Ct)).ShouldBeDone();
        (await f.NewClear().ClearAsync(Ct)).ShouldBe(ClearResult.Done);

        // Fields and a kind this build does not know are kept by the consent layer; seed them into the stored document.
        var stored = Parsed(f.ReadConsents()).AsObject();
        stored["futureField"] = "kept";
        stored["kinds"]!.AsObject()["future-kind"] = new JsonObject { ["note"] = "kept" };
        f.Fs.File.WriteAllText(f.ConsentsPath, stored.ToJsonString());
        var onDisk = Parsed(f.ReadConsents());
        f.Store.Load().Health.ShouldBe(ConsentFileHealth.Ok, "the seeded record still reads");
        (onDisk["kinds"]!["usage-history"]!["clearedAt"] is not null).ShouldBeTrue("the record holds clearedAt");
        onDisk["kinds"]!["usage-history"]!["answers"]![0]!["action"]!.GetValue<string>().ShouldBe("give");
        onDisk["kinds"]!["agent-names"]!["answers"]![0]!["action"]!.GetValue<string>().ShouldBe("decline");

        var export = await f.NewExport().BuildAsync(Ct);

        JsonNode.DeepEquals(export["consents"], onDisk).ShouldBeTrue("consents is the stored document, field for field");
        export["consents"]!["kinds"]!["usage-history"]!["clearedAt"].ShouldNotBeNull();
        export["consents"]!["kinds"]!["usage-history"]!["answers"]![0]!["textVersion"].ShouldNotBeNull();
        export["consents"]!["kinds"]!["usage-history"]!["answers"]![0]!["at"].ShouldNotBeNull();
        export["consents"]!["futureField"]!.GetValue<string>().ShouldBe("kept");
        export["consents"]!["kinds"]!["future-kind"]!["note"]!.GetValue<string>().ShouldBe("kept");
        export["consents"]!["kinds"]!["agent-names"]!["answers"]![0]!["action"]!.GetValue<string>().ShouldBe("decline");
    }

    [Fact]
    public async Task Export_HoldsAsideConsentFiles()
    {
        var f = new ConsentFixture();
        const string damaged = "{\"schemaVersion\":1,\"kinds\":{\"usage-history\":{\"answers\":[ \u00e9 broken";
        f.WriteRoot("consents.json", damaged);
        await f.GiveHistoryAsync();
        var aside = f.AsideFiles().ShouldHaveSingleItem();
        f.Fs.File.ReadAllText(aside).ShouldBe(damaged, "the unreadable record was renamed aside by the give");

        var export = await f.NewExport().BuildAsync(Ct);

        var entry = Items(export, "asideConsentFiles").ShouldHaveSingleItem();
        ((string)entry["name"]!).ShouldBe(f.Fs.Path.GetFileName(aside), "the leaf name, not a path");
        ((string)entry["text"]!).ShouldBe(damaged);

        // The control: a fixture without an aside file exports an empty array.
        var other = new ConsentFixture();
        await other.GiveHistoryAsync();
        other.AsideFiles().ShouldBeEmpty();
        Items(await other.NewExport().BuildAsync(Ct), "asideConsentFiles").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("never-asked")]
    [InlineData("declined")]
    [InlineData("withdrawn-after-data")]
    public async Task Export_NoConsentNoData_ReturnsConsentRecordOnly(string state)
    {
        var f = new ConsentFixture();
        switch (state)
        {
            case "never-asked":
                break;
            case "declined":
                (await f.Service.DeclineAsync(ConsentKinds.UsageHistory, Ct)).ShouldBeDone();
                break;
            default:
                await f.GiveHistoryAsync();
                await SeededAsync(f);
                (await f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct)).ShouldBeDone();
                break;
        }

        f.Fs.Directory.Exists(f.Folder).ShouldBeFalse("no snapshots folder");
        if (state == "never-asked")
        {
            f.AllFiles().ShouldBeEmpty("no data root at all");
        }

        var export = await f.NewExport().BuildAsync(Ct);

        if (state == "never-asked")
        {
            export["consents"].ShouldBeNull();
        }
        else
        {
            export["consents"].ShouldNotBeNull("the consent record is in the export");
            var answers = export["consents"]!["kinds"]!["usage-history"]!["answers"]!.AsArray();
            answers.Last()!["action"]!.GetValue<string>().ShouldBe(state == "declined" ? "decline" : "withdraw");
        }

        Items(export, "rows").ShouldBeEmpty();
        Items(export, "nameRows").ShouldBeEmpty();
        Items(export, "asideConsentFiles").ShouldBeEmpty();
        Items(export, "unreadableStoreFiles").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("salt-readable")]
    [InlineData("salt-unreadable")]
    public async Task Export_NeverHoldsSalt(string state)
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        UseSaltThatJsonEscapes(f);
        await SeededAsync(f);
        await f.Rows.RefreshHasherAsync();
        var another = f.Rows.Slice("main.jsonl", StoreFixture.Day(12, 9), session: "s9");
        var saltText = f.Fs.File.ReadAllText(f.Rows.SaltPath);
        var salt = (string)Parsed(saltText)["salt"]!;
        var saltId = (string)Parsed(saltText)["saltId"]!;
        salt.ShouldBe(SaltThatJsonEscapes);
        // JSON escapes + and / in both the salt file and the export, so the check uses the longest run of letters and digits of the salt.
        var fragment = LongestPlainPartOf(salt);
        fragment.Length.ShouldBeGreaterThan(7, "a salt fragment long enough to find");
        if (state == "salt-unreadable")
        {
            // Truncated JSON that still holds the base64 salt: the paused state.
            f.Fs.File.WriteAllText(f.Rows.SaltPath, saltText[..(saltText.LastIndexOf('}') - 1)]);
            (await f.UpsertAsync(another)).ShouldBe(SnapshotStoreResult.SaltUnreadable, "the store is paused");
        }

        f.Fs.File.ReadAllText(f.Rows.SaltPath).ShouldContain(fragment, Case.Sensitive, "the salt file holds the salt string");
        var stored = LinesOf(f, f.Folder);
        stored.Count.ShouldBe(7);
        stored.ShouldAllBe(row => (string?)row["saltId"] == saltId, "the stored rows hold the salt's id");

        var export = await f.NewExport().BuildAsync(Ct);

        StringsIn(export).ShouldNotContain(text => text.Contains(salt, StringComparison.Ordinal), "the export never holds the salt");
        export.ToJsonString().ShouldNotContain(fragment, Case.Sensitive, "nor any part of it, escaped or not");
        var rows = Items(export, "rows");
        rows.Count.ShouldBe(7);
        rows.ShouldAllBe(row => (string?)row["saltId"] == saltId, "every row keeps its saltId");
    }

    [Fact]
    public async Task Export_AsideFileUnreadable_NameKeptTextNull()
    {
        var f = new ConsentFixture();
        const string damaged = "{ not a record";
        await f.GiveHistoryAsync();
        await SeededAsync(f);
        f.WriteRoot("consents.json", damaged);
        await f.GiveHistoryAsync();
        var aside = f.AsideFiles().ShouldHaveSingleItem();
        var fired = false;
        f.Rows.Hooked!.BeforeReadAllBytes = path =>
        {
            if (path == aside)
            {
                fired = true;
                throw new IOException("The file is locked.");
            }
        };

        var export = await f.NewExport().BuildAsync(Ct);

        fired.ShouldBeTrue("the aside file's bytes were read through the hooked file system");
        var entry = Items(export, "asideConsentFiles").ShouldHaveSingleItem();
        ((string)entry["name"]!).ShouldBe(f.Fs.Path.GetFileName(aside));
        entry["text"].ShouldBeNull("the bytes could not be read");
        Items(export, "rows").Count.ShouldBe(7, "the rest of the export is complete");
        export["consents"].ShouldNotBeNull();

        // The control: a readable file gives its text.
        f.Rows.Hooked.BeforeReadAllBytes = null;
        var again = await f.NewExport().BuildAsync(Ct);
        ((string)Items(again, "asideConsentFiles").ShouldHaveSingleItem()["text"]!).ShouldBe(damaged);
    }

    [Fact]
    public async Task Export_ConsentsUnreadableInPlace_HoldsItsText()
    {
        var f = new ConsentFixture();
        const string damaged = "{\"schemaVersion\":1,\"kinds\":{\"usage-history\":";
        f.WriteRoot("consents.json", damaged);
        f.Store.Load().Health.ShouldBe(ConsentFileHealth.Unreadable);
        f.AsideFiles().ShouldBeEmpty("no give has renamed it aside");

        var export = await f.NewExport().BuildAsync(Ct);

        export["consents"].ShouldBeNull();
        ((string)FileEntry(export, "otherStoreFiles", "consents.json")["text"]!).ShouldBe(damaged);
        f.AsideFiles().ShouldBeEmpty("the export renames nothing aside");
        f.Fs.File.ReadAllText(f.ConsentsPath).ShouldBe(damaged, "the record stays where it was");
    }

    [Theory]
    [InlineData("index-garbage", SnapshotHealth.IndexUnreadable)]
    [InlineData("journal-garbage", SnapshotHealth.JournalUnreadable)]
    [InlineData("both-garbage", SnapshotHealth.IndexUnreadable)]
    [InlineData("index-missing", SnapshotHealth.IndexUnreadable)]
    [InlineData("healthy", SnapshotHealth.Ok)]
    public async Task Export_StoreUnreadable_HoldsRowsAndUnreadableFileText(string state, SnapshotHealth health)
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        await SeededAsync(f);
        const string garbageIndex = "{ index garbage";
        const string garbageJournal = "{ journal garbage";
        var expected = new Dictionary<string, string>();
        switch (state)
        {
            case "index-garbage" or "both-garbage":
                f.Fs.File.WriteAllText(f.Rows.IndexPath, garbageIndex);
                expected["index.json"] = garbageIndex;
                break;
            case "index-missing":
                f.Fs.File.Delete(f.Rows.IndexPath);
                break;
            default:
                break;
        }

        if (state is "journal-garbage" or "both-garbage")
        {
            f.Fs.File.WriteAllText(f.Rows.JournalPath, garbageJournal);
            expected["write-pending.json"] = garbageJournal;
        }

        var read = await f.Snapshots.ReadAsync(Ct);
        read.Health.ShouldBe(health, "the store's health is the one this row is about");
        read.Rows.Count.ShouldBe(7, "the rows are still read in this state");

        var export = await f.NewExport().BuildAsync(Ct);

        Items(export, "rows").Count.ShouldBe(read.Rows.Count, "the rows ReadAsync returns");
        Items(export, "nameRows").Count.ShouldBe(read.Names.Count, "the name rows ReadAsync returns");
        var listed = Items(export, "unreadableStoreFiles");
        listed.Select(i => (string)i["name"]!).Order(StringComparer.Ordinal).ShouldBe(expected.Keys.Order(StringComparer.Ordinal));
        foreach (var (name, text) in expected)
        {
            ((string)FileEntry(export, "unreadableStoreFiles", name)["text"]!).ShouldBe(text);
        }
    }

    [Fact]
    public async Task Export_ClearPending_HoldsEverythingStillOnDisk()
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        await SeededAsync(f);
        var onDiskRows = LinesOf(f, f.Folder);
        var onDiskNames = LinesOf(f, f.Rows.NamesFolder);
        f.Rows.Hooked!.BeforeDelete = path =>
        {
            if (path.StartsWith(f.Folder, StringComparison.Ordinal))
            {
                throw new IOException("delete failed");
            }
        };
        (await f.NewClear().ClearAsync(Ct)).ShouldBe(ClearResult.Failed);
        f.Rows.Hooked.BeforeDelete = null;
        f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeTrue("the Clear left its marker");
        LinesOf(f, f.Folder).Count.ShouldBe(onDiskRows.Count, "the month files are still there");
        (Parsed(f.ReadConsents())["kinds"]!["usage-history"]!["clearedAt"] is not null).ShouldBeTrue("the record holds clearedAt");

        var export = await f.NewExport().BuildAsync(Ct);

        ShouldHoldSameObjects(Items(export, "rows"), onDiskRows, "rows");
        ShouldHoldSameObjects(Items(export, "nameRows"), onDiskNames, "name rows");
        (export["consents"]!["kinds"]!["usage-history"]!["clearedAt"] is not null).ShouldBeTrue("the exported record holds clearedAt");
    }

    [Theory]
    [InlineData("clear")]
    [InlineData("withdrawal")]
    public async Task Export_DuringClearOrWithdrawal_SeesOneStateNeverAMix(string operation)
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        await SeededAsync(f);
        LinesOf(f, f.Folder).Count.ShouldBe(7, "the rows are stored before the operation starts");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocked = false;
        f.Rows.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination == f.ConsentsPath && !blocked)
            {
                blocked = true;
                entered.SetResult();
                release.Task.GetAwaiter().GetResult();
            }
        };

        // The operation runs on a host thread: its exclusive body completes synchronously and would block the test thread in the hook.
        var running = operation == "clear"
            ? Task.Run(async () => (await f.NewClear().ClearAsync(Ct)).ShouldBe(ClearResult.Done), TestContext.Current.CancellationToken)
            : Task.Run(async () => (await f.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct)).ShouldBeDone(), TestContext.Current.CancellationToken);
        await entered.Task;
        var exporting = f.NewExport().BuildAsync(Ct);
        release.SetResult();
        await running;
        var export = await exporting;

        Items(export, "rows").ShouldBeEmpty("the export shows the state after the operation, whole");
        Items(export, "nameRows").ShouldBeEmpty();
        var usage = export["consents"]!["kinds"]!["usage-history"]!;
        if (operation == "clear")
        {
            (usage["clearedAt"] is not null).ShouldBeTrue("the Clear's time is in the record the rows were removed with");
        }
        else
        {
            ((string)usage["answers"]!.AsArray().Last()!["action"]!).ShouldBe("withdraw");
        }

        Items(export, "asideConsentFiles").ShouldBeEmpty();
    }

    private const string TempText = "{\"left\":\"by a crash\"}";

    [Theory]
    [InlineData("cleared-json")]
    [InlineData("marker-no-folder")]
    [InlineData("marker-with-folder")]
    [InlineData("month-tmp")]
    [InlineData("index-tmp")]
    [InlineData("journal-tmp")]
    [InlineData("cleared-tmp")]
    [InlineData("names-tmp")]
    [InlineData("consents-tmp")]
    [InlineData("marker-tmp")]
    [InlineData("control")]
    public async Task Export_OtherStoredFiles_HoldsTheClearTimeAndTempFiles(string state)
    {
        var f = new ConsentFixture();
        var expected = new Dictionary<string, string>(StringComparer.Ordinal);
        switch (state)
        {
            case "cleared-json":
                await f.GiveHistoryAsync();
                await SeededAsync(f);
                f.Fs.File.Delete(f.ConsentsPath);
                (await f.Snapshots.ClearAsync(f.Clock.GetUtcNow(), Ct)).ShouldBe(SnapshotStoreResult.Written);
                f.Fs.File.Exists(f.ConsentsPath).ShouldBeFalse("the record is missing, so it holds no clearedAt");
                expected["cleared.json"] = f.Fs.File.ReadAllText(f.Fs.Path.Combine(f.Folder, "cleared.json"));
                break;
            case "marker-no-folder":
                f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)));
                f.Files.Succeeds = false;
                (await f.NewClear().ClearAsync(Ct)).ShouldBe(ClearResult.Failed);
                f.Fs.Directory.Exists(f.Folder).ShouldBeFalse("there is no snapshots folder");
                f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeTrue("the Clear left its marker");
                f.WriteRoot("snapshots.clear-pending.tmp", TempText);
                expected["snapshots.clear-pending"] = f.Fs.File.ReadAllText(f.Rows.MarkerPath);
                expected["snapshots.clear-pending.tmp"] = TempText;
                break;
            case "marker-with-folder":
                await f.GiveBothAsync();
                await SeededAsync(f);
                await StopClearAsync(f);
                f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeTrue("the Clear left its marker");
                f.Fs.Directory.Exists(f.Folder).ShouldBeTrue();
                expected["snapshots.clear-pending"] = f.Fs.File.ReadAllText(f.Rows.MarkerPath);
                break;
            case "marker-tmp":
                f.WriteRoot("snapshots.clear-pending.tmp", TempText);
                expected["snapshots.clear-pending.tmp"] = TempText;
                break;
            case "consents-tmp":
                f.WriteRoot("consents.json.tmp", TempText);
                expected["consents.json.tmp"] = TempText;
                break;
            case "names-tmp":
                f.WriteFolder("names/2026-12.jsonl.tmp", TempText);
                expected["names/2026-12.jsonl.tmp"] = TempText;
                break;
            case "month-tmp":
                f.WriteFolder("2026-12.jsonl.tmp", TempText);
                expected["2026-12.jsonl.tmp"] = TempText;
                break;
            case "index-tmp":
                f.WriteFolder("index.json.tmp", TempText);
                expected["index.json.tmp"] = TempText;
                break;
            case "journal-tmp":
                f.WriteFolder("write-pending.json.tmp", TempText);
                expected["write-pending.json.tmp"] = TempText;
                break;
            case "cleared-tmp":
                f.WriteFolder("cleared.json.tmp", TempText);
                expected["cleared.json.tmp"] = TempText;
                break;
            default:
                await f.GiveBothAsync();
                await SeededAsync(f);
                break;
        }

        var export = await f.NewExport().BuildAsync(Ct);

        var listed = Items(export, "otherStoreFiles").Select(i => (string)i["name"]!).ToList();
        foreach (var (name, text) in expected)
        {
            ((string)FileEntry(export, "otherStoreFiles", name)["text"]!).ShouldBe(text);
        }

        if (state == "control")
        {
            listed.ShouldNotContain("cleared.json");
            listed.ShouldNotContain(name => name.EndsWith(".tmp", StringComparison.Ordinal) || name.StartsWith("snapshots.clear-pending", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Export_NeverHoldsSalt_WhenItsTempFileIsLeft()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        UseSaltThatJsonEscapes(f);
        await SeededAsync(f);
        var salt = (string)Parsed(f.Fs.File.ReadAllText(f.Rows.SaltPath))["salt"]!;
        salt.ShouldBe(SaltThatJsonEscapes);
        f.WriteFolder("salt.json.tmp", f.Fs.File.ReadAllText(f.Rows.SaltPath));

        var export = await f.NewExport().BuildAsync(Ct);

        StringsIn(export).ShouldNotContain(text => text.Contains(salt, StringComparison.Ordinal), "the export never holds the salt, also not from its temp file");
        // The text of a store file is embedded as it is, so there the salt is escaped twice; only this part of it reads the same.
        export.ToJsonString().ShouldNotContain(LongestPlainPartOf(salt), Case.Sensitive, "nor any part of it, escaped or not");
        Items(export, "otherStoreFiles").Select(i => (string)i["name"]!).ShouldNotContain("salt.json.tmp");
    }

    [Theory]
    [InlineData("garbage-month")]
    [InlineData("name-file-bad-line")]
    [InlineData("journal-names")]
    [InlineData("exclusion-stopped")]
    [InlineData("index")]
    [InlineData("unknown-property")]
    [InlineData("duplicate-key")]
    [InlineData("control")]
    public async Task Export_OtherStoredFiles_HoldsWhatNoFieldCarries(string state)
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        await SeededAsync(f);
        var expected = new Dictionary<string, string>(StringComparer.Ordinal);
        var nameRowsBefore = (await f.Snapshots.ReadAsync(Ct)).Names.Count;
        var monthDecember = f.Rows.MonthPath("2026-12");
        var monthNovember = f.Rows.MonthPath("2026-11");
        switch (state)
        {
            case "garbage-month":
                f.Fs.File.WriteAllText(monthNovember, "garbage, not a row\n");
                f.Rows.Stored("2026-11").ShouldBeEmpty("the store reads zero rows from the file");
                expected["2026-11.jsonl"] = f.Fs.File.ReadAllText(monthNovember);
                break;
            case "name-file-bad-line":
            {
                var namesPath = f.Rows.NamesPath("2026-12");
                var lines = f.Fs.File.ReadAllLines(namesPath);
                lines.Length.ShouldBe(2, "two good name lines before the bad one is laid between them");
                f.Fs.File.WriteAllText(namesPath, lines[0] + "\nnot a name row\n" + lines[1] + "\n");
                (await f.Snapshots.ReadAsync(Ct)).Names.Count.ShouldBe(nameRowsBefore, "the good lines are still read");
                expected["names/2026-12.jsonl"] = f.Fs.File.ReadAllText(namesPath);
                break;
            }

            case "journal-names":
            {
                var namesFolder = f.Rows.NamesFolder;
                f.Rows.Hooked!.BeforeMove = (_, destination) =>
                {
                    if (destination.StartsWith(namesFolder, StringComparison.Ordinal))
                    {
                        throw new IOException("Killed before the name file moved.");
                    }
                };
                var rows = new[] { f.Rows.Slice("main.jsonl", StoreFixture.Day(10, 1), session: "s9") };
                NameRecord[] names = [new NameRecord(rows[0].ContributionId, NameKinds.Skill, "journal-only-name", 1)];
                await Should.ThrowAsync<IOException>(() => f.Snapshots.UpsertAsync(rows, names, StoreFixture.SessionsOf(rows), StoreFixture.Built, Ct));
                f.Rows.Hooked.BeforeMove = null;
                f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)));
                f.Fs.File.Exists(f.Rows.JournalPath).ShouldBeTrue("the write stopped after the journal");
                var journalText = f.Fs.File.ReadAllText(f.Rows.JournalPath);
                journalText.ShouldContain("journal-only-name", Case.Sensitive, "the journal holds a name part");
                (await f.Snapshots.ReadAsync(Ct)).Names.Count.ShouldBe(nameRowsBefore, "agent-names is not given, so the journal's names are not read");
                expected["write-pending.json"] = journalText;
                break;
            }

            case "exclusion-stopped":
            {
                var before = f.Rows.Stored("2026-12").Select(r => r.SessionId + "/" + r.Source).ToList();
                before.ShouldContain("s1/claude");
                before.ShouldContain("c1/copilot");
                f.Rows.Hooked!.BeforeMove = (_, destination) =>
                {
                    if (destination == monthDecember)
                    {
                        throw new IOException("Killed before the month file moved.");
                    }
                };
                await Should.ThrowAsync<IOException>(() => f.Snapshots.RemoveSessionsAsync([new SessionKeyRef("claude", "s1")], Ct));
                f.Rows.Hooked.BeforeMove = null;
                f.Fs.File.Exists(f.Rows.JournalPath).ShouldBeTrue("the exclusion stopped after the journal");
                f.Rows.Stored("2026-12").Count.ShouldBe(before.Count, "the month file still holds both sessions' rows");
                var read = await f.Snapshots.ReadAsync(Ct);
                read.Rows.ShouldNotContain(r => r.Source == "claude" && r.SessionId == "s1", "the store no longer reads the excluded session");
                read.Rows.ShouldContain(r => r.Source == "copilot" && r.SessionId == "c1");
                f.Fs.File.Exists(monthDecember + ".tmp").ShouldBeTrue("the stopped move left its temp file");
                expected["2026-12.jsonl"] = f.Fs.File.ReadAllText(monthDecember);
                expected["write-pending.json"] = f.Fs.File.ReadAllText(f.Rows.JournalPath);
                expected["2026-12.jsonl.tmp"] = f.Fs.File.ReadAllText(monthDecember + ".tmp");
                break;
            }

            case "index":
                expected["index.json"] = f.Fs.File.ReadAllText(f.Rows.IndexPath);
                break;
            case "unknown-property":
            {
                var line = f.Fs.File.ReadAllLines(monthNovember).Single();
                f.Fs.File.WriteAllText(monthNovember, line[..^1] + ",\"addedByHand\":1}\n");
                f.Rows.Stored("2026-11").ShouldHaveSingleItem("the store still reads the row, so parsing alone would call the file whole");
                expected["2026-11.jsonl"] = f.Fs.File.ReadAllText(monthNovember);
                break;
            }

            case "duplicate-key":
            {
                var line = f.Fs.File.ReadAllLines(monthNovember).Single();
                var second = JsonNode.Parse(line)!.AsObject();
                second["inputTokens"] = 12345;
                f.Fs.File.WriteAllText(monthNovember, line + "\n" + second.ToJsonString() + "\n");
                var read = await f.Snapshots.ReadAsync(Ct);
                read.Health.ShouldBe(SnapshotHealth.Ok);
                read.Rows.Count(r => r.SessionId == "s2").ShouldBe(1, "the store keeps one row for the key");
                expected["2026-11.jsonl"] = f.Fs.File.ReadAllText(monthNovember);
                break;
            }

            default:
                f.Fs.File.Exists(f.Rows.JournalPath).ShouldBeFalse("no journal in the control");
                f.Fs.File.Exists(f.Rows.IndexPath).ShouldBeTrue();
                expected["index.json"] = f.Fs.File.ReadAllText(f.Rows.IndexPath);
                break;
        }

        var export = await f.NewExport().BuildAsync(Ct);

        var listed = Items(export, "otherStoreFiles").Select(i => (string)i["name"]!).ToList();
        foreach (var (name, text) in expected)
        {
            ((string)FileEntry(export, "otherStoreFiles", name)["text"]!).ShouldBe(text);
        }

        if (state == "control")
        {
            listed.ShouldBe(["index.json"], "only the index: every month and name file is exported whole by the rows and name rows");
        }
        else if (state == "exclusion-stopped")
        {
            Items(export, "rows").ShouldNotContain(r => (string)r["sessionId"]! == "s1" && (string)r["source"]! == "claude", "the excluded rows are in no other field");
        }
        else if (state == "name-file-bad-line")
        {
            Items(export, "nameRows").Count.ShouldBe(nameRowsBefore, "the good lines are still in the name rows");
        }
    }

    /// <summary>Every directory and every file of the mock file system with its bytes, read around the hooks.</summary>
    private static Dictionary<string, string> Image(ConsentFixture f)
    {
        var mock = f.Rows.Mock!;
        var image = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var directory in mock.AllDirectories)
        {
            image["dir:" + directory] = string.Empty;
        }

        foreach (var file in mock.AllFiles)
        {
            image["file:" + file] = Convert.ToBase64String(mock.File.ReadAllBytes(file));
        }

        return image;
    }

    private static async Task StopClearAsync(ConsentFixture f)
    {
        f.Rows.Hooked!.BeforeDelete = path =>
        {
            if (path.StartsWith(f.Folder, StringComparison.Ordinal))
            {
                throw new IOException("delete failed");
            }
        };
        (await f.NewClear().ClearAsync(Ct)).ShouldBe(ClearResult.Failed);
        f.Rows.Hooked.BeforeDelete = null;
    }

    private static string LockOf(ConsentFixture f) => f.Fs.Path.Combine(f.Root, "snapshots.lock");

    [Theory]
    [InlineData("no-data-root")]
    [InlineData("consent-record-only")]
    [InlineData("data-present")]
    [InlineData("folder-present-lock-deleted")]
    [InlineData("paused")]
    [InlineData("index-unreadable")]
    [InlineData("clear-pending")]
    [InlineData("consents-unreadable-in-place")]
    [InlineData("clear-stopped-index-gone")]
    public async Task Export_WritesNothingToDisk(string state)
    {
        var f = new ConsentFixture();
        switch (state)
        {
            case "no-data-root":
                f.Fs.Directory.Exists(f.Root).ShouldBeFalse("there is no data root");
                break;
            case "consent-record-only":
                f.Seed(Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)));
                f.Fs.File.Exists(f.ConsentsPath).ShouldBeTrue();
                f.Fs.Directory.Exists(f.Folder).ShouldBeFalse("there is no snapshots folder");
                f.Fs.File.Exists(LockOf(f)).ShouldBeFalse("there is no lock file");
                break;
            case "data-present":
                await f.GiveBothAsync();
                await SeededAsync(f);
                f.Fs.File.Exists(LockOf(f)).ShouldBeTrue("the lock file exists");
                break;
            case "folder-present-lock-deleted":
                await f.GiveBothAsync();
                await SeededAsync(f);
                f.Rows.Mock!.File.Delete(LockOf(f));
                f.Fs.Directory.Exists(f.Folder).ShouldBeTrue();
                f.Fs.File.Exists(LockOf(f)).ShouldBeFalse("the lock file is gone");
                break;
            case "paused":
                await f.GiveHistoryAsync();
                await SeededAsync(f);
                f.Fs.File.Delete(f.Rows.SaltPath);
                f.Fs.File.Exists(f.Rows.SaltPath).ShouldBeFalse("the salt is missing");
                break;
            case "index-unreadable":
                await f.GiveBothAsync();
                await SeededAsync(f);
                f.Fs.File.WriteAllText(f.Rows.IndexPath, "{ index garbage");
                (await f.Snapshots.ReadAsync(Ct)).Health.ShouldBe(SnapshotHealth.IndexUnreadable);
                break;
            case "clear-pending":
                await f.GiveBothAsync();
                await SeededAsync(f);
                await StopClearAsync(f);
                f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeTrue("the Clear left its marker");
                break;
            case "consents-unreadable-in-place":
                f.WriteRoot("consents.json", "{\"schemaVersion\":1,\"kinds\":{\"usage-history\":");
                f.Store.Load().Health.ShouldBe(ConsentFileHealth.Unreadable);
                f.AsideFiles().ShouldBeEmpty("nothing is renamed aside");
                break;
            case "clear-stopped-index-gone":
                await f.GiveBothAsync();
                await SeededAsync(f);
                await StopClearAsync(f);
                f.Rows.Mock!.File.Delete(f.Rows.IndexPath);
                f.Fs.File.Exists(f.Rows.IndexPath).ShouldBeFalse("the index is gone");
                f.Fs.File.Exists(f.Rows.MarkerPath).ShouldBeTrue("the marker is kept");
                LinesOf(f, f.Folder).ShouldNotBeEmpty("the month files are still there");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(state), state, null);
        }

        var before = Image(f);
        List<string> calls = [];
        f.Rows.Hooked!.BeforeDelete = path => calls.Add("delete:" + f.Fs.Path.GetFileName(path));
        f.Rows.Hooked.BeforeMove = (source, destination) => calls.Add("move:" + source + ">" + destination);
        f.Rows.HookedDir!.BeforeDirectoryDelete = path => calls.Add("directory-delete:" + path);

        await f.NewExport().BuildAsync(Ct);

        f.Rows.Hooked.BeforeDelete = null;
        f.Rows.Hooked.BeforeMove = null;
        f.Rows.HookedDir.BeforeDirectoryDelete = null;
        var after = Image(f);
        after.Keys.Order(StringComparer.Ordinal).ShouldBe(before.Keys.Order(StringComparer.Ordinal), "the same files and directories");
        foreach (var (path, bytes) in before)
        {
            after[path].ShouldBe(bytes, path + " is unchanged");
        }

        calls.ShouldBe(state == "folder-present-lock-deleted" ? ["delete:snapshots.lock"] : [], "no move, no directory delete, and a delete only of the lock the export itself created");
    }

    [Theory]
    [InlineData("lock-present")]
    [InlineData("lock-deleted")]
    [InlineData("control-no-failure")]
    public async Task Export_StoreReadFails_Throws(string state)
    {
        var f = new ConsentFixture();
        await f.GiveBothAsync();
        await SeededAsync(f);
        if (state == "lock-deleted")
        {
            f.Rows.Mock!.File.Delete(LockOf(f));
            f.Fs.File.Exists(LockOf(f)).ShouldBeFalse("the lock file is gone");
        }

        f.Fs.Directory.Exists(f.Folder).ShouldBeTrue();
        var fired = 0;
        if (state != "control-no-failure")
        {
            f.Rows.Hooked!.BeforeReadAllLines = path =>
            {
                if (path.StartsWith(f.Folder, StringComparison.Ordinal) && path.EndsWith(".jsonl", StringComparison.Ordinal))
                {
                    fired++;
                    throw new IOException("read failed");
                }
            };
        }

        var before = Image(f);
        if (state == "control-no-failure")
        {
            var export = await f.NewExport().BuildAsync(Ct);
            Items(export, "rows").Count.ShouldBe(7, "without a failing read the export is made");
            return;
        }

        await Should.ThrowAsync<IOException>(() => f.NewExport().BuildAsync(Ct));

        fired.ShouldBeGreaterThan(0, "the failing read happened");
        f.Fs.File.Exists(LockOf(f)).ShouldBe(state == "lock-present", "a lock the export created is removed, one that was there stays");
        Image(f).Keys.Order(StringComparer.Ordinal).ShouldBe(before.Keys.Order(StringComparer.Ordinal), "the file system is as it was");
    }
}
