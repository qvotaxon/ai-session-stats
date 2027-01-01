using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Infrastructure.Consent;

/// <summary>Restricts a file to the current user. False when the restriction could not be set.</summary>
internal interface IConsentFileAccess
{
    bool TryRestrictToCurrentUser(string file);
}

/// <summary>The file <c>consents.json</c> in the data root (ADR-0021 amendments of #543 and #562).</summary>
internal sealed class ConsentStore(IFileSystem fs, IOptions<SessionInsightsOptions> options, IConsentFileAccess access)
{
    internal const string FileName = "consents.json";
    private const string AsidePattern = "consents.unreadable-*.json";
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private static readonly JsonDocumentOptions NoDuplicateProperties = new() { AllowDuplicateProperties = false };

    public string Root => options.Value.ResolveDataRoot();

    public string Path => fs.Path.Combine(Root, FileName);

    /// <summary>
    /// Reads the file. A file that cannot be opened, is from a newer version or cannot be parsed is <see cref="ConsentFileHealth.Unreadable"/>,
    /// and <see cref="ConsentRecord.Problem"/> says which. Only a read that finds no file is <see cref="ConsentFileHealth.Missing"/>: no
    /// separate existence test, which can answer "no" for a file that this account may not see (#924).
    /// </summary>
    public ConsentRecord Load()
    {
        string text;
        try
        {
            text = ReadText();
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new ConsentRecord(ConsentFileHealth.Missing, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ConsentRecord(ConsentFileHealth.Unreadable, null, ConsentRecordProblem.CannotOpen);
        }

        try
        {
            // A duplicate property is malformed: without this it would only fail later, as an ArgumentException that escapes this method.
            var node = JsonNode.Parse(text, documentOptions: NoDuplicateProperties);
            return IsNewer(node) ? new ConsentRecord(ConsentFileHealth.Unreadable, null, ConsentRecordProblem.Newer) : ConsentRecord.Parse(node);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException or InvalidCastException or NullReferenceException)
        {
            return new ConsentRecord(ConsentFileHealth.Unreadable, null);
        }
    }

    private static bool IsNewer(JsonNode? node) =>
        node is JsonObject root && root["schemaVersion"] is JsonValue value
        && value.TryGetValue<long>(out var version) && version > ConsentRecord.SchemaVersion;

    /// <summary>A read that fails with an IOException is tried once more, so a transient sharing violation does not make a valid file unreadable.</summary>
    private string ReadText()
    {
        try
        {
            return fs.File.ReadAllText(Path);
        }
        catch (IOException)
        {
            return fs.File.ReadAllText(Path);
        }
    }

    /// <summary>Writes through a <c>.tmp</c> with a user-only ACL, flushed before the replace. False, with nothing written, when the ACL cannot be set.</summary>
    public bool Write(ConsentRecord record)
    {
        fs.Directory.CreateDirectory(Root);
        var temp = Path + ".tmp";
        fs.File.WriteAllBytes(temp, []);
        if (!access.TryRestrictToCurrentUser(temp))
        {
            fs.File.Delete(temp);
            return false;
        }

        using (var stream = fs.FileStream.New(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(Utf8.GetBytes(record.Root.ToJsonString(Indented)));
            stream.Flush(flushToDisk: true);
        }

        fs.File.Move(temp, Path, overwrite: true);
        return true;
    }

    /// <summary>Renames an unreadable file to <c>consents.unreadable-&lt;UTC yyyyMMddTHHmmssZ&gt;.json</c>; the ACL travels with it.</summary>
    public void RenameAside(DateTimeOffset now)
    {
        var stamp = now.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture);
        fs.File.Move(Path, fs.Path.Combine(Root, "consents.unreadable-" + stamp + ".json"), overwrite: false);
    }

    public IReadOnlyList<string> AsideFiles() =>
        fs.Directory.Exists(Root) ? [.. fs.Directory.GetFiles(Root, AsidePattern)] : [];

    public void DeleteAsideFiles()
    {
        foreach (var file in AsideFiles())
        {
            fs.File.Delete(file);
        }
    }
}
