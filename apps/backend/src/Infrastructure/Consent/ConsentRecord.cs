using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Infrastructure.Consent;

internal enum ConsentFileHealth
{
    Ok,
    Missing,
    Unreadable,
}

/// <summary>
/// The content of <c>consents.json</c>. It keeps the document as read, so that entries of kinds this version does not write, and
/// fields it does not know, are written back unchanged.
/// </summary>
internal sealed class ConsentRecord
{
    public const int SchemaVersion = 1;

    public ConsentRecord(ConsentFileHealth health, JsonObject? root)
    {
        Health = health;
        Root = root ?? new JsonObject { ["schemaVersion"] = SchemaVersion, ["kinds"] = new JsonObject() };
    }

    public ConsentFileHealth Health { get; }

    public JsonObject Root { get; }

    private JsonObject Kinds => Root["kinds"]!.AsObject();

    public DateTimeOffset? ClearedAt =>
        Kinds[ConsentKinds.UsageHistory]?["clearedAt"] is { } value ? Parse((string)value!) : null;

    /// <summary>Reads the whole document and fails with a <see cref="FormatException"/> or <see cref="InvalidOperationException"/> when any answer cannot be read.</summary>
    public static ConsentRecord Parse(JsonNode? node)
    {
        if (node is not JsonObject root || (int?)root["schemaVersion"] != SchemaVersion || root["kinds"] is not JsonObject)
        {
            throw new FormatException("consents.json has no readable header");
        }

        var record = new ConsentRecord(ConsentFileHealth.Ok, root);
        foreach (var kind in record.Kinds.Select(k => k.Key))
        {
            _ = record.Answers(kind);
        }

        _ = record.ClearedAt;
        return record;
    }

    public IReadOnlyList<ConsentAnswer> Answers(string kind)
    {
        if (Kinds[kind]?["answers"] is not JsonArray array)
        {
            return [];
        }

        return
        [
            .. array.Select(item => new ConsentAnswer(
                ((string?)item!["action"]) switch
                {
                    "give" => ConsentAction.Give,
                    "decline" => ConsentAction.Decline,
                    "withdraw" => ConsentAction.Withdraw,
                    _ => throw new FormatException("unknown action"),
                },
                (int)item["textVersion"]!,
                Parse((string)item["at"]!))),
        ];
    }

    public void Append(string kind, ConsentAnswer answer)
    {
        if (Kinds[kind] is not JsonObject entry)
        {
            Kinds[kind] = entry = new JsonObject();
        }

        if (entry["answers"] is not JsonArray array)
        {
            entry["answers"] = array = [];
        }

        array.Add(new JsonObject
        {
            ["action"] = answer.Action.ToString().ToLowerInvariant(),
            ["textVersion"] = answer.TextVersion,
            ["at"] = answer.At.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
        });
    }

    /// <summary>Sets the Clear watermark of <c>usage-history</c>, to the millisecond like the answer times. A later stored time stays.</summary>
    public void SetClearedAt(DateTimeOffset at)
    {
        if (ClearedAt is { } stored && stored > at)
        {
            return;
        }

        if (Kinds[ConsentKinds.UsageHistory] is not JsonObject entry)
        {
            Kinds[ConsentKinds.UsageHistory] = entry = new JsonObject();
        }

        entry["clearedAt"] = at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
    }

    public void RemoveClearedAt() => (Kinds[ConsentKinds.UsageHistory] as JsonObject)?.Remove("clearedAt");

    private static DateTimeOffset Parse(string text) =>
        DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
}
