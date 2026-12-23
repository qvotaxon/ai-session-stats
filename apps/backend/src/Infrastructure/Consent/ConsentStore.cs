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

    public bool Exists => fs.File.Exists(Path);

    public string Path => fs.Path.Combine(Root, FileName);

    /// <summary>Reads the file. A file that cannot be read, or whose schema version is not this one, is <see cref="ConsentFileHealth.Unreadable"/>.</summary>
    public ConsentRecord Load()
    {
        if (!fs.File.Exists(Path))
        {
            return new ConsentRecord(ConsentFileHealth.Missing, null);
        }

        try
        {
            // A duplicate property is malformed: without this it would only fail later, as an ArgumentException that escapes this method.
            return ConsentRecord.Parse(JsonNode.Parse(ReadText(), documentOptions: NoDuplicateProperties));
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException or InvalidCastException or IOException or UnauthorizedAccessException or NullReferenceException)
        {
            return new ConsentRecord(ConsentFileHealth.Unreadable, null);
        }
    }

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
