using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using SessionInsights.Application.Terminals;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Insights;
using SessionInsights.Infrastructure.Snapshots;

namespace SessionInsights.Infrastructure.Common;

/// <summary>
/// Whether the content of a file is what the app writes there. Property names are compared exactly as the app writes them. One verdict
/// per file and check is kept. Content that cannot be read or parsed is not ours. A file that is in use has no verdict yet: it counts as
/// not ours until <see cref="TryFilesInUseAgain"/> lets it be read again.
/// </summary>
internal sealed class OwnDataContent(IFileSystem fs)
{
    /// <summary>A file above this size is not read and is not ours. Far above anything the app writes in one file.</summary>
    private const int MaxContentBytes = 32 * 1024 * 1024;

    private const int TokenLength = 43;
    private const int SharingViolation = unchecked((int)0x80070020);
    private const int LockViolation = unchecked((int)0x80070021);
    private static readonly JsonDocumentOptions NoDuplicateProperties = new() { AllowDuplicateProperties = false };
    private static readonly JsonDocumentOptions AnyDepth = new() { MaxDepth = int.MaxValue };

    private readonly Dictionary<(string Path, string Check), bool> verdicts = [];
    private readonly HashSet<string> inUse = new(StringComparer.OrdinalIgnoreCase);

    public bool HasFilesInUse => inUse.Count > 0;

    public void TryFilesInUseAgain() => inUse.Clear();

    public bool IsEmpty(string path) => Verdict(path, () => fs.FileInfo.New(path).Length == 0);

    public bool IsConsentRecord(string path) => IsJson(path, root =>
        root.ValueKind == JsonValueKind.Object
        && Has(root, "schemaVersion", JsonValueKind.Number)
        && Has(root, "kinds", JsonValueKind.Object));

    /// <summary>The rule of <c>DataRoot.ValidToken</c> in the launcher.</summary>
    public bool IsToken(string path) => Verdict(path, () =>
    {
        if (!Fits(path))
        {
            return false;
        }

        var token = fs.File.ReadAllText(path).Trim();
        return token.Length == TokenLength && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    });

    public bool IsTerminalSettings(string path) => IsJson(path, root =>
        HasExactly(root, "Terminal")
        && Has(root, "Terminal", JsonValueKind.String)
        && TerminalOptions.IsValid(root.GetProperty("Terminal").GetString()));

    public bool IsNotificationSwitch(string path) => IsJson(path, root =>
        HasExactly(root, "enabled") && root.GetProperty("enabled").ValueKind is JsonValueKind.True or JsonValueKind.False);

    public bool IsExcludedSessions(string path) => IsJson(path, root =>
        root.ValueKind == JsonValueKind.Array
        && root.EnumerateArray().All(item => item.ValueKind == JsonValueKind.String && SessionIdFormat.IsValid(item.GetString())));

    public bool IsClaudeAllowance(string path) => IsJson(path, root => HasExactly(root, "updatedAt", "fiveHour", "sevenDay"));

    public bool IsNotificationState(string path) => IsJson(path, root =>
        HasExactly(root, "windowsState") && Has(root, "windowsState", JsonValueKind.String));

    /// <summary>The check of the store's salt: a salt id, and a salt in base64.</summary>
    public bool IsSalt(string path) => IsJson(path, root =>
        root.ValueKind == JsonValueKind.Object
        && Has(root, "saltId", JsonValueKind.String)
        && Has(root, "salt", JsonValueKind.String)
        && root.GetProperty("saltId").GetString()!.Length > 0
        && root.GetProperty("salt").GetString() is { Length: > 0 } salt
        && Convert.FromBase64String(salt).Length > 0);

    public bool IsCleared(string path) => IsJson(path, root =>
        root.ValueKind == JsonValueKind.Object
        && Has(root, "schemaVersion", JsonValueKind.Number)
        && Has(root, "clearedAt", JsonValueKind.String)
        && root.GetProperty("clearedAt").TryGetDateTimeOffset(out _));

    /// <summary>The withdrawal record of a kind (#627). Other fields are allowed, so that a record of a newer version still counts.</summary>
    public bool IsWithdrawDone(string path) => IsJson(path, root =>
        root.ValueKind == JsonValueKind.Object
        && Has(root, "withdrawnAt", JsonValueKind.String)
        && root.GetProperty("withdrawnAt").TryGetDateTimeOffset(out _));

    public bool IsReport(string path, string sessionId, int version) => IsJson(path, root =>
        root.ValueKind == JsonValueKind.Object
        && Has(root, "sessionId", JsonValueKind.String)
        && string.Equals(root.GetProperty("sessionId").GetString(), sessionId, StringComparison.OrdinalIgnoreCase)
        && Has(root, "version", JsonValueKind.Number)
        && root.GetProperty("version").TryGetInt32(out var written)
        && written == version);

    /// <summary>
    /// The rule of a Clear and a withdrawal for a store file (<see cref="OwnSnapshotFiles.Kind.IsProvablyForeign"/>), with one difference:
    /// the uninstall keeps a file that cannot be read at all.
    /// </summary>
    public bool IsNotProvablyForeign(string path, OwnSnapshotFiles.Kind kind) => Verdict(path, () =>
    {
        if (!Fits(path))
        {
            return false;
        }

        using var bytes = new MemoryStream(fs.File.ReadAllBytes(path));
        return !kind.IsProvablyForeign(bytes);
    });

    /// <summary>A SQLite file with our <c>application_id</c>, of any size. A SQLite header alone is never proof.</summary>
    public bool IsMarkedDatabase(string path) => Verdict(path, () => DatabaseHeader(path) is { Marked: true });

    /// <summary>
    /// A renamed-aside database goes by its name, which only the app makes, unless its content may be somebody else's: a SQLite file
    /// without our mark, or a complete JSON document. A file that is no SQLite file and too large to read as JSON stays.
    /// </summary>
    public bool IsRemovableCopy(string path) => Verdict(path, () =>
        DatabaseHeader(path) is { } header ? header.Marked : Fits(path) && !IsCompleteJson(path));

    /// <summary>
    /// The notice record with at least one notice as the app writes it: an id, a known event, a recorded time and the name of the
    /// database or of one of its copies. It proves that the folder is the app's.
    /// </summary>
    public bool HasNotice(string path) => IsJson(path, root =>
        root.ValueKind == JsonValueKind.Object
        && Has(root, InsightsNotices.ListName, JsonValueKind.Array)
        && root.GetProperty(InsightsNotices.ListName).EnumerateArray().Any(IsNotice));

    private static bool IsNotice(JsonElement entry) =>
        entry.ValueKind == JsonValueKind.Object
        && Has(entry, InsightsNotices.IdName, JsonValueKind.String)
        && Has(entry, InsightsNotices.EventName, JsonValueKind.String)
        && InsightsNotices.Events.Contains(entry.GetProperty(InsightsNotices.EventName).GetString()!)
        && Has(entry, InsightsNotices.RecordedName, JsonValueKind.String)
        && entry.GetProperty(InsightsNotices.RecordedName).TryGetDateTimeOffset(out _)
        && Has(entry, InsightsNotices.FileName, JsonValueKind.String)
        && IsDatabaseName(entry.GetProperty(InsightsNotices.FileName).GetString()!);

    private static bool IsDatabaseName(string name) =>
        string.Equals(name, OwnInsightsFiles.DatabaseFileName, StringComparison.OrdinalIgnoreCase)
        || OwnInsightsFiles.CorruptCopy().IsMatch(name);

    private (int Version, bool Marked)? DatabaseHeader(string path)
    {
        Span<byte> header = stackalloc byte[DatabaseVersionProbe.MarkedHeaderLength];
        using var file = fs.File.OpenRead(path);
        return file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length
            ? DatabaseVersionProbe.ReadHeader(header)
            : null;
    }

    /// <summary>As in <see cref="OwnSnapshotFiles.Kind.IsProvablyForeign"/>, a byte order mark decides the encoding.</summary>
    private bool IsCompleteJson(string path)
    {
        try
        {
            using var reader = new StreamReader(fs.File.OpenRead(path), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            using var document = JsonDocument.Parse(reader.ReadToEnd(), AnyDepth);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public bool HasContributionLine(string path) => Verdict(path, () =>
        Fits(path) && fs.File.ReadLines(path).Any(line => SnapshotJson.TryParse(line, out Application.Snapshots.ContributionRecord? _)));

    public bool HasNameLine(string path) => Verdict(path, () =>
        Fits(path) && fs.File.ReadLines(path).Any(line => SnapshotJson.TryParse(line, out Application.Snapshots.NameRecord? _)));

    /// <summary>A line of a per-prompt month file, of any schema version: a newer one is the app's own too.</summary>
    public bool HasPromptLine(string path) => Verdict(path, () => Fits(path) && fs.File.ReadLines(path).Any(IsPromptLine));

    private static bool IsPromptLine(string line)
    {
        try
        {
            using var document = JsonDocument.Parse(line, NoDuplicateProperties);
            var row = document.RootElement;
            return row.ValueKind == JsonValueKind.Object
                && Has(row, "schemaVersion", JsonValueKind.Number)
                && Has(row, "promptId", JsonValueKind.String)
                && Has(row, "sessionId", JsonValueKind.String)
                && Has(row, "saltId", JsonValueKind.String);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private bool IsJson(string path, Func<JsonElement, bool> check, [CallerMemberName] string name = "") => Verdict(
        path,
        () =>
        {
            if (!Fits(path))
            {
                return false;
            }

            using var document = JsonDocument.Parse(fs.File.ReadAllText(path), NoDuplicateProperties);
            return check(document.RootElement);
        },
        name);

    private bool Fits(string path) => fs.FileInfo.New(path).Length <= MaxContentBytes;

    private bool Verdict(string path, Func<bool> read, [CallerMemberName] string check = "")
    {
        if (verdicts.TryGetValue((path, check), out var known))
        {
            return known;
        }

        if (inUse.Contains(path))
        {
            return false;
        }

        try
        {
            return verdicts[(path, check)] = read();
        }
        catch (IOException ex) when (ex.HResult is SharingViolation or LockViolation)
        {
            inUse.Add(path);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException
            or FormatException or ArgumentException)
        {
            return verdicts[(path, check)] = false;
        }
    }

    private static bool Has(JsonElement root, string name, JsonValueKind kind) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == kind;

    /// <summary>An object with these properties and no other.</summary>
    private static bool HasExactly(JsonElement root, params string[] names) =>
        root.ValueKind == JsonValueKind.Object
        && root.EnumerateObject().Count() == names.Length
        && names.All(name => root.TryGetProperty(name, out _));
}
