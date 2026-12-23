using System;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text.Json;
using SessionInsights.Application.Terminals;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Snapshots;

namespace SessionInsights.Infrastructure.Common;

/// <summary>Whether the content of a file is what the app writes there. Property names are compared exactly as the app writes them.</summary>
internal sealed class OwnDataContent(IFileSystem fs, Action<TimeSpan> wait)
{
    private const int Retries = 5;
    private const int TokenLength = 43;
    private static readonly JsonDocumentOptions NoDuplicateProperties = new() { AllowDuplicateProperties = false };

    /// <summary>
    /// Runs a check on a file. Content that cannot be read or parsed is not ours. A read that fails because the file is in use is tried
    /// again, as a delete is.
    /// </summary>
    public bool Passes(string path, Func<string, bool> check)
    {
        for (var retry = 0; ; retry++)
        {
            try
            {
                return check(path);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return false;
            }
            catch (IOException) when (retry < Retries)
            {
                wait(TimeSpan.FromSeconds(1));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException
                or FormatException or ArgumentException)
            {
                return false;
            }
        }
    }

    public bool IsEmpty(string path) => fs.FileInfo.New(path).Length == 0;

    public bool IsConsentRecord(string path) => IsJson(path, root =>
        root.ValueKind == JsonValueKind.Object
        && Has(root, "schemaVersion", JsonValueKind.Number)
        && Has(root, "kinds", JsonValueKind.Object));

    /// <summary>The rule of <c>DataRoot.ValidToken</c> in the launcher.</summary>
    public bool IsToken(string path)
    {
        var token = fs.File.ReadAllText(path).Trim();
        return token.Length == TokenLength && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    }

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

    public bool IsReport(string path, string sessionId, int version) => IsJson(path, root =>
        root.ValueKind == JsonValueKind.Object
        && Has(root, "sessionId", JsonValueKind.String)
        && string.Equals(root.GetProperty("sessionId").GetString(), sessionId, StringComparison.OrdinalIgnoreCase)
        && Has(root, "version", JsonValueKind.Number)
        && root.GetProperty("version").TryGetInt32(out var written)
        && written == version);

    public bool HasContributionLine(string path) =>
        fs.File.ReadLines(path).Any(line => SnapshotJson.TryParse(line, out Application.Snapshots.ContributionRecord? _));

    public bool HasNameLine(string path) =>
        fs.File.ReadLines(path).Any(line => SnapshotJson.TryParse(line, out Application.Snapshots.NameRecord? _));

    private bool IsJson(string path, Func<JsonElement, bool> check)
    {
        using var document = JsonDocument.Parse(fs.File.ReadAllText(path), NoDuplicateProperties);
        return check(document.RootElement);
    }

    private static bool Has(JsonElement root, string name, JsonValueKind kind) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == kind;

    /// <summary>An object with these properties and no other.</summary>
    private static bool HasExactly(JsonElement root, params string[] names) =>
        root.ValueKind == JsonValueKind.Object
        && root.EnumerateObject().Count() == names.Length
        && names.All(name => root.TryGetProperty(name, out _));
}
