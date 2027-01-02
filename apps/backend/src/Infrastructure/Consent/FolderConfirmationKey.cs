using System;
using System.IO;
using System.IO.Abstractions;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;

namespace SessionInsights.Infrastructure.Consent;

internal enum FolderConfirmationKeyState
{
    Ok,
    Missing,
    Unreadable,
}

/// <summary>
/// The key of <see cref="FolderConfirmationHash"/> (issue #657), in its own file <c>folder-confirmation.key</c> in the data root, user-only
/// like <c>consents.json</c>. It is not part of the grant salt: a Clear removes the salt and keeps this key, while a withdrawal of
/// <c>usage-history</c> (#728) and the uninstall (#597) remove it. It is never exported, logged or printed; <see cref="ToString"/> is the type name.
/// The file is not a consent file, an aside file or usage data, so it does not count as stored data.
/// </summary>
internal sealed class FolderConfirmationKey(IFileSystem fs, IOptions<SessionInsightsOptions> options, IConsentFileAccess access)
{
    internal const string FileName = "folder-confirmation.key";
    private const int KeyLength = 32;
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private string Root => options.Value.ResolveDataRoot();

    private string Path => fs.Path.Combine(Root, FileName);

    /// <summary>The key when the file holds a valid one. Anything else that exists (not JSON, another schema version, a key that is not 32 bytes of base64) is unreadable.</summary>
    public FolderConfirmationKeyState Read(out byte[]? key)
    {
        key = null;
        if (!fs.File.Exists(Path))
        {
            return FolderConfirmationKeyState.Missing;
        }

        try
        {
            var node = JsonNode.Parse(fs.File.ReadAllText(Path));
            if (node is JsonObject root && (int?)root["schemaVersion"] == 1 && (string?)root["key"] is { } text
                && Convert.FromBase64String(text) is { Length: KeyLength } bytes)
            {
                key = bytes;
                return FolderConfirmationKeyState.Ok;
            }
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            // Unreadable, whatever the reason: the caller replaces the key, which makes every earlier hash a non-match.
        }

        return FolderConfirmationKeyState.Unreadable;
    }

    /// <summary>
    /// The key, created when it is missing or unreadable (the replacement makes every earlier hash a non-match, which fails closed). Written
    /// through a user-only <c>.tmp</c> and moved into place. Null, with nothing left behind, when the restriction could not be set.
    /// </summary>
    public byte[]? Ensure()
    {
        if (Read(out var existing) == FolderConfirmationKeyState.Ok)
        {
            return existing;
        }

        var key = RandomNumberGenerator.GetBytes(KeyLength);
        fs.Directory.CreateDirectory(Root);
        var temp = Path + ".tmp";
        fs.File.WriteAllBytes(temp, []);
        if (!access.TryRestrictToCurrentUser(temp))
        {
            fs.File.Delete(temp);
            return null;
        }

        var content = new JsonObject { ["schemaVersion"] = 1, ["key"] = Convert.ToBase64String(key) }.ToJsonString();
        using (var stream = fs.FileStream.New(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(Utf8.GetBytes(content));
            stream.Flush(flushToDisk: true);
        }

        fs.File.Move(temp, Path, overwrite: true);
        return key;
    }

    /// <summary>Whether the key or a <c>.tmp</c> of it is there.</summary>
    public bool Exists => fs.File.Exists(Path) || fs.File.Exists(Path + ".tmp");

    /// <summary>Removes the key and a <c>.tmp</c> that an earlier <see cref="Ensure"/> left. A delete that fails throws.</summary>
    public void Delete()
    {
        foreach (var file in new[] { Path + ".tmp", Path })
        {
            // Asked first: a delete in a folder that does not exist throws.
            if (fs.File.Exists(file))
            {
                fs.File.Delete(file);
            }
        }
    }

    public override string ToString() => nameof(FolderConfirmationKey);
}
