using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Snapshots;

namespace SessionInsights.Infrastructure.Insights;

internal enum InsightsNoticeEvent
{
    Renamed,
    Deleted,
    NewerNoticed,
    UnreadableNoticed,
}

/// <summary>Something the user must be told about a database file. It holds a bare file name and times, never record content.</summary>
internal sealed record InsightsNotice(
    string Id, InsightsNoticeEvent Event, string File, DateTimeOffset RecordedAt, DateTimeOffset? AcknowledgedAt);

/// <summary>
/// The notice record <c>DataRoot\insights\notices.json</c> (ADR-0021, amendment of #619). A caller holds the lock of the kind. An
/// operation that cannot read or write the record throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>, so
/// that no file is renamed or deleted without its notice. A damaged record starts again empty. What a newer version added to the file
/// is kept when it is rewritten. The file goes with its last notice.
/// </summary>
internal sealed class InsightsNotices(
    IFileSystem fs, IOptions<SessionInsightsOptions> options, ISnapshotFolderAccess access, TimeProvider time, ILogger<InsightsNotices> logger)
{
    private const int CurrentSchemaVersion = 1;
    private const string SchemaVersionName = "schemaVersion";
    public const string ListName = "insightsNotices";
    public const string IdName = "id";
    public const string EventName = "event";
    public const string FileName = "file";
    public const string RecordedName = "recordedAt";
    private const string AcknowledgedName = "acknowledgedAt";

    /// <summary>In the order of <see cref="InsightsNoticeEvent"/>.</summary>
    public static readonly ImmutableArray<string> Events =["renamed", "deleted", "newer-noticed", "unreadable-noticed"];

    private readonly string folder = fs.Path.Combine(options.Value.ResolveDataRoot(), OwnInsightsFiles.SaltFolderName);

    private string NoticesPath => fs.Path.Combine(folder, OwnInsightsFiles.NoticesFileName);

    public InsightsNotice Record(InsightsNoticeEvent noticeEvent, string file)
    {
        var notice = new InsightsNotice(
            Guid.NewGuid().ToString("N"), noticeEvent, file, time.GetUtcNow(), AcknowledgedAt: null);
        var root = Read();
        Entries(root).Add((JsonNode)new JsonObject
        {
            [IdName] = notice.Id,
            [EventName] = Events[(int)noticeEvent],
            [FileName] = file,
            [RecordedName] = Text(notice.RecordedAt),
        });
        Write(root);
        return notice;
    }

    /// <summary>
    /// Records, before the move, that the database is renamed aside to <paramref name="file"/>. An unacknowledged rename that never
    /// happened (no copy, and no notice that one was deleted) takes the new name and time instead, so that retries on a locked file
    /// do not pile up notices. An acknowledged one is never reused: the user would not be told of the new rename.
    /// </summary>
    public InsightsNotice RecordRename(string file)
    {
        var root = Read();
        var entries = Entries(root).OfType<JsonObject>().ToList();
        var deleted = entries.Where(e => Is(e, InsightsNoticeEvent.Deleted)).Select(e => String(e, FileName)).ToHashSet();
        var entry = entries.FirstOrDefault(e => Is(e, InsightsNoticeEvent.Renamed)
            && Time(e, AcknowledgedName) is null
            && !deleted.Contains(String(e, FileName))
            && !Exists(String(e, FileName)!));
        if (entry is null)
        {
            return Record(InsightsNoticeEvent.Renamed, file);
        }

        var at = time.GetUtcNow();
        entry[FileName] = file;
        entry[RecordedName] = Text(at);
        Write(root);
        return new InsightsNotice(String(entry, IdName)!, InsightsNoticeEvent.Renamed, file, at, AcknowledgedAt: null);
    }

    /// <summary>Marks a notice as seen and keeps its recorded time. False when there is no notice with this id.</summary>
    public bool Acknowledge(string id)
    {
        var root = Read();
        var entry = Entries(root).OfType<JsonObject>().FirstOrDefault(e => String(e, IdName) == id);
        if (entry is null)
        {
            return false;
        }

        if (Time(entry, AcknowledgedName) is null)
        {
            entry[AcknowledgedName] = Text(time.GetUtcNow());
            Write(root);
        }

        return true;
    }

    /// <summary>Marks every open <c>renamed</c> notice as seen, after a delete by the user, in one write.</summary>
    public void AcknowledgeRenames()
    {
        var root = Read();
        var open = Entries(root).OfType<JsonObject>()
            .Where(e => Is(e, InsightsNoticeEvent.Renamed) && Time(e, AcknowledgedName) is null)
            .ToList();
        if (open.Count == 0)
        {
            return;
        }

        foreach (var entry in open)
        {
            entry[AcknowledgedName] = Text(time.GetUtcNow());
        }

        Write(root);
    }

    /// <summary>The notices of the events this version knows, in the order they were recorded.</summary>
    public IReadOnlyList<InsightsNotice> List() =>
    [
        .. from entry in Entries(Read()).OfType<JsonObject>()
           let noticeEvent = Events.IndexOf(String(entry, EventName)!)
           where noticeEvent >= 0
           select new InsightsNotice(
               String(entry, IdName)!,
               (InsightsNoticeEvent)noticeEvent,
               String(entry, FileName)!,
               Time(entry, RecordedName)!.Value,
               Time(entry, AcknowledgedName)),
    ];

    /// <summary>
    /// Removes the notices whose file is gone and that are acknowledged, or were recorded more than the retention ago. A notice about
    /// a file that still exists stays.
    /// </summary>
    public void RemoveExpired()
    {
        var root = Read();
        var entries = Entries(root);
        var cutoff = InsightsRetention.Cutoff(LocalDay(time.GetUtcNow()));
        var expired = entries.OfType<JsonObject>()
            .Where(entry => !Exists(String(entry, FileName)!)
                && !HasSideFileOfACopy(String(entry, FileName)!)
                &&(Time(entry, AcknowledgedName) is not null || LocalDay(Time(entry, RecordedName)!.Value) < cutoff))
            .ToList();
        if (expired.Count == 0)
        {
            return;
        }

        foreach (var entry in expired)
        {
            entries.Remove(entry);
        }

        if (entries.Count == 0)
        {
            fs.File.Delete(NoticesPath);
        }
        else
        {
            Write(root);
        }
    }

    private bool Exists(string file) => fs.File.Exists(fs.Path.Combine(folder, fs.Path.GetFileName(file)));

    /// <summary>A side file of a copy keeps the notice of that copy: without it nobody would find the file again.</summary>
    private bool HasSideFileOfACopy(string file) =>
        OwnInsightsFiles.CorruptCopy().IsMatch(file) && OwnInsightsFiles.SideSuffixes.Any(suffix => Exists(file + suffix));

    private static bool Is(JsonObject entry, InsightsNoticeEvent noticeEvent) => String(entry, EventName) == Events[(int)noticeEvent];

    private static JsonArray Entries(JsonObject root) => root[ListName]!.AsArray();

    private static string? String(JsonObject entry, string name) =>
        entry[name] is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    private static DateTimeOffset? Time(JsonObject entry, string name) =>
        DateTimeOffset.TryParse(String(entry, name), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null;

    private static string Text(DateTimeOffset at) => at.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private DateOnly LocalDay(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, time.LocalTimeZone).DateTime);

    /// <summary>The stored object, with a list that holds only entries with an id, a file and a recorded time.</summary>
    private JsonObject Read()
    {
        var root = Parse() ?? new JsonObject();
        if (root[SchemaVersionName] is not JsonValue)
        {
            root[SchemaVersionName] = CurrentSchemaVersion;
        }

        if (root[ListName] is not JsonArray entries)
        {
            root[ListName] = new JsonArray();
            return root;
        }

        for (var i = entries.Count - 1; i >= 0; i--)
        {
            if (entries[i] is not JsonObject entry
                || String(entry, IdName) is null
                || String(entry, FileName) is null
                || Time(entry, RecordedName) is null)
            {
                logger.LogWarning("A damaged entry of the notice record was dropped");
                entries.RemoveAt(i);
            }
        }

        return root;
    }

    /// <summary>Nothing when there is no record, or when the file is damaged or somebody else's. An I/O error is thrown.</summary>
    private JsonObject? Parse()
    {
        if (InsightsFiles.IsForeign(fs, NoticesPath, OwnInsightsFiles.Notices))
        {
            return null;
        }

        try
        {
            var text = fs.File.ReadAllText(NoticesPath);
            var options = new JsonDocumentOptions { AllowDuplicateProperties = false };
            using (var document = JsonDocument.Parse(text, options))
            {
                Decode(document.RootElement);
            }

            if (JsonNode.Parse(text, documentOptions: options) is JsonObject root && root[ListName] is JsonArray)
            {
                return root;
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // Cut off, no JSON or a name or text that is none (an unpaired surrogate): damaged, as a root of the wrong shape is.
        }

        logger.LogWarning("The notice record is damaged and starts again empty");
        return null;
    }

    /// <summary>
    /// Decodes every name and text once. The parser accepts an unpaired surrogate escape and throws only when it is read, which
    /// would otherwise happen anywhere later.
    /// </summary>
    private static void Decode(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    _ = property.Name;
                    Decode(property.Value);
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    Decode(item);
                }

                break;
            case JsonValueKind.String:
                _ = element.GetString();
                break;
        }
    }

    private void Write(JsonObject root)
    {
        if (!InsightsFiles.TryCreateRestrictedFolder(fs, logger, access, folder))
        {
            throw new IOException("The access rule of the insights folder cannot be set, so the notice record is not written.");
        }

        InsightsFiles.WriteAtomic(fs, logger, NoticesPath, root.ToJsonString(), OwnInsightsFiles.Notices);
    }
}
