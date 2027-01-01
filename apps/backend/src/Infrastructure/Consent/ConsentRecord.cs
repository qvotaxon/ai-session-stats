using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using SessionInsights.Application.Insights;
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

    /// <summary>The kinds this version knows. Only their entries are checked; another entry stays as it is (#924).</summary>
    private static readonly string[] KnownKinds =
    [
        ConsentKinds.UsageHistory,
        ConsentKinds.AgentNames,
        InsightsConsentKinds.PromptRecords,
        InsightsConsentKinds.EffortRatings,
        InsightsConsentKinds.BuildTestOutcomes,
    ];

    public ConsentRecord(ConsentFileHealth health, JsonObject? root, ConsentRecordProblem? problem = null)
    {
        Health = health;
        Problem = problem ?? (health == ConsentFileHealth.Unreadable ? ConsentRecordProblem.Damaged : ConsentRecordProblem.None);
        Root = root ?? new JsonObject { ["schemaVersion"] = SchemaVersion, ["kinds"] = new JsonObject() };
    }

    public ConsentFileHealth Health { get; }

    /// <summary>Why the record is <see cref="ConsentFileHealth.Unreadable"/>; none otherwise. Only damaged content is ever renamed aside.</summary>
    public ConsentRecordProblem Problem { get; }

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
        foreach (var kind in KnownKinds)
        {
            if (record.Kinds[kind] is JsonObject entry && entry.ContainsKey("answers") && entry["answers"] is not JsonArray)
            {
                throw new FormatException("answers is not a list");
            }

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
                Parse((string)item["at"]!),
                Revision(item["revision"]),
                Label(item["textVariant"]),
                Label(item["surface"]),
                Label(item["form"]),
                Confirmation(item["folderConfirmation"]))),
        ];
    }

    /// <summary>
    /// Absent or null is "none". Anything but an object with a <c>folders</c> array of objects that each hold the strings <c>source</c>,
    /// <c>kind</c> and <c>hash</c> fails the read (the file is then unreadable). The strings are kept as written, and other members stay in the document.
    /// </summary>
    private static FolderConfirmation? Confirmation(JsonNode? node)
    {
        if (node is null)
        {
            return null;
        }

        var folders = node.AsObject()["folders"]?.AsArray() ?? throw new FormatException("folderConfirmation has no folders");
        return new FolderConfirmation(
        [
            .. folders.Select(folder => new ConfirmedFolder(
                Required(folder, "source"),
                Required(folder, "kind"),
                Required(folder, "hash"))),
        ]);
    }

    private static string Required(JsonNode? folder, string name) =>
        (string?)folder!.AsObject()[name] ?? throw new FormatException($"a confirmed folder has no {name}");

    /// <summary>Absent or null is "not recorded". A value of the wrong type, or below 1, fails the read (the file is then unreadable).</summary>
    private static int? Revision(JsonNode? node) =>
        (int?)node is { } revision
            ? revision >= 1 ? revision : throw new FormatException("revision is below 1")
            : null;

    /// <summary>Absent or null is "not recorded". Any string is kept as written, so a value from a newer build reads; a non-string fails the read.</summary>
    private static string? Label(JsonNode? node) => (string?)node;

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

        var written = new JsonObject
        {
            ["action"] = answer.Action.ToString().ToLowerInvariant(),
            ["textVersion"] = answer.TextVersion,
            ["at"] = answer.At.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
        };

        // A field that is not recorded is left out, so the answer keeps the shape that older builds read.
        if (answer.Revision is { } revision)
        {
            written["revision"] = revision;
        }

        if (answer.TextVariant is { } variant)
        {
            written["textVariant"] = variant;
        }

        if (answer.Form is { } form)
        {
            written["form"] = form;
        }

        if (answer.Surface is { } surface)
        {
            written["surface"] = surface;
        }

        if (answer.FolderConfirmation is { } confirmation)
        {
            written["folderConfirmation"] = new JsonObject
            {
                ["folders"] = new JsonArray(
                    [.. confirmation.Folders.Select(folder => (JsonNode)new JsonObject
                    {
                        ["source"] = folder.Source,
                        ["kind"] = folder.Kind,
                        ["hash"] = folder.Hash,
                    })]),
            };
        }

        array.Add(written);
    }

    /// <summary>
    /// The watermark of one kind. <see cref="Parse(JsonNode?)"/> checks only that of <c>usage-history</c>, so that an unreadable value of
    /// another kind stays that kind's problem and never makes the record unreadable (issue #620).
    /// </summary>
    public ConsentTimeRead ReadClearedAt(string kind)
    {
        if ((Kinds[kind] as JsonObject)?["clearedAt"] is not { } value)
        {
            return new ConsentTimeRead(ConsentTimeState.None, null);
        }

        try
        {
            return new ConsentTimeRead(ConsentTimeState.Ok, Parse((string)value!));
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException)
        {
            return new ConsentTimeRead(ConsentTimeState.Unreadable, null);
        }
    }

    /// <summary>Sets the delete watermark of a kind, to the millisecond like the answer times. A later stored time stays.</summary>
    public void SetClearedAt(DateTimeOffset at, string kind = ConsentKinds.UsageHistory)
    {
        if (ReadClearedAt(kind).At is { } stored && stored > at)
        {
            return;
        }

        if (Kinds[kind] is not JsonObject entry)
        {
            Kinds[kind] = entry = new JsonObject();
        }

        entry["clearedAt"] = at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
    }

    /// <returns>Whether there was a watermark to remove.</returns>
    public bool RemoveClearedAt(string kind = ConsentKinds.UsageHistory) => (Kinds[kind] as JsonObject)?.Remove("clearedAt") ?? false;

    /// <summary>
    /// Empties the <c>folders</c> list of every <c>folderConfirmation</c> of <c>usage-history</c> (issue #728). The answer, its time,
    /// the empty list and any other member stay, so the record still reads and still says that a confirmation was given.
    /// </summary>
    /// <returns>Whether anything changed.</returns>
    public bool EmptyConfirmedFolders()
    {
        if (Kinds[ConsentKinds.UsageHistory]?["answers"] is not JsonArray answers)
        {
            return false;
        }

        var changed = false;
        foreach (var answer in answers)
        {
            if (answer?["folderConfirmation"]?["folders"] is JsonArray { Count: > 0 } folders)
            {
                folders.Clear();
                changed = true;
            }
        }

        return changed;
    }

    private static DateTimeOffset Parse(string text) =>
        DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
}
