using System;
using System.Globalization;
using System.IO.Abstractions;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Snapshots;

namespace SessionInsights.Infrastructure.Consent;

/// <summary>The export of what the usage history has stored (issue #553): see <see cref="IUsageHistoryExport"/>.</summary>
internal sealed class UsageHistoryExport(ISnapshotStore snapshots, ConsentStore consents, IFileSystem fs, TimeProvider clock) : IUsageHistoryExport
{
    /// <summary>The version of the export's own format; the rows keep their own <c>schemaVersion</c>.</summary>
    public const int SchemaVersion = 1;

    public async Task<JsonObject> BuildAsync(CancellationToken cancellationToken)
    {
        // The consent files are read inside the store's hold (the callback), so a Clear or a withdrawal never shows half its work.
        var (store, consent) = await snapshots.ReadForExportAsync(export => (export, ReadConsentFiles()), cancellationToken).ConfigureAwait(false);
        var read = store.Read;

        // A stable order: the store's own order depends on dictionary order. No field is derived from the rows (ADR-0029, item 7).
        var rows = read.Rows
            .OrderBy(r => r.Day)
            .ThenBy(r => r.ContributionId, StringComparer.Ordinal)
            .Select(r => JsonSerializer.SerializeToNode(r, SnapshotJson.Options));
        var names = read.Names
            .OrderBy(n => n.ContributionId, StringComparer.Ordinal)
            .ThenBy(n => n.Kind, StringComparer.Ordinal)
            .ThenBy(n => n.Name, StringComparer.Ordinal)
            .Select(n => JsonSerializer.SerializeToNode(n, SnapshotJson.Options));

        return new JsonObject
        {
            ["exportedAt"] = clock.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
            ["schemaVersion"] = SchemaVersion,
            ["consents"] = consent.Record,
            ["asideConsentFiles"] = Files(consent.Aside),
            ["rows"] = new JsonArray(rows.ToArray()),
            ["nameRows"] = new JsonArray(names.ToArray()),
            ["unreadableStoreFiles"] = Files(store.UnreadableFiles.OrderBy(file => file.Name, StringComparer.Ordinal)),
            ["otherStoreFiles"] = Files(store.OtherFiles.Concat(consent.Other).OrderBy(file => file.Name, StringComparer.Ordinal)),
        };
    }

    private ConsentFiles ReadConsentFiles()
    {
        // The record is read through the consent store, which takes no lock of its own, so this is safe inside the store's hold.
        var record = consents.Load();
        List<StoreFileText> other = [];
        if (record.Health == ConsentFileHealth.Unreadable)
        {
            // Not renamed aside: an export writes nothing. The damaged text is still stored personal data, so it goes in the copy.
            other.Add(new StoreFileText(fs.Path.GetFileName(consents.Path), TextOf(consents.Path)));
        }

        // A crash between the temp file and the replace leaves this copy of the record behind.
        if (fs.File.Exists(consents.Path + ".tmp"))
        {
            other.Add(new StoreFileText(fs.Path.GetFileName(consents.Path) + ".tmp", TextOf(consents.Path + ".tmp")));
        }

        var aside = consents.AsideFiles()
            .Select(path => new StoreFileText(fs.Path.GetFileName(path), TextOf(path)))
            .OrderBy(file => file.Name, StringComparer.Ordinal)
            .ToList();
        return new ConsentFiles(record.Health == ConsentFileHealth.Ok ? record.Root.DeepClone() : null, aside, other);
    }

    private static JsonArray Files(IEnumerable<StoreFileText> files) =>
        new([.. files.Select(file => (JsonNode)new JsonObject { ["name"] = file.Name, ["text"] = file.Text })]);

    /// <summary>The file as UTF-8 text with replacement characters and no byte order mark; null when its bytes cannot be read.</summary>
    private string? TextOf(string path)
    {
        try
        {
            var bytes = fs.File.ReadAllBytes(path);
            var start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            return Encoding.UTF8.GetString(bytes, start, bytes.Length - start);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private sealed record ConsentFiles(JsonNode? Record, List<StoreFileText> Aside, List<StoreFileText> Other);
}
