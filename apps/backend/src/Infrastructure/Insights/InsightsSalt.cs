using System;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Snapshots;

namespace SessionInsights.Infrastructure.Insights;

/// <summary>
/// The project-hash salt that the insights kinds share, in <c>DataRoot\insights\insights-salt.json</c> (ADR-0021, amendment of #619,
/// decision 9). It is created only when no salt file and no insights data exist, by a temp file that is moved into place with a move
/// that never overwrites. A salt that is lost while data exists, or that cannot be read, pauses writing and is never replaced
/// automatically. Only <see cref="InsightsSaltRemoval"/> deletes a salt for good. A caller holds the lock of a given kind.
/// </summary>
internal sealed class InsightsSalt(
    IFileSystem fs, IOptions<SessionInsightsOptions> options, ISnapshotFolderAccess access, ILogger<InsightsSalt> logger) : IInsightsSalt
{
    private const int CurrentSchemaVersion = 1;

    private readonly string root = options.Value.ResolveDataRoot();

    private enum SaltState
    {
        Missing,
        Ok,
        Unreadable,
    }

    private string Folder => fs.Path.Combine(root, OwnInsightsFiles.SaltFolderName);

    private string SaltPath => fs.Path.Combine(Folder, OwnInsightsFiles.SaltFileName);

    public ProjectHasher? GetOrCreate()
    {
        var state = Read(out var hasher);
        if (state == SaltState.Ok)
        {
            return hasher;
        }

        if (state == SaltState.Unreadable)
        {
            logger.LogWarning("Insights writing is paused: the salt cannot be read");
            return null;
        }

        if (InsightsFiles.HoldsInsightsData(fs, root))
        {
            // Another kind may have created the salt and written its first row between the two looks.
            if (Read(out hasher) == SaltState.Ok)
            {
                return hasher;
            }

            logger.LogWarning("Insights writing is paused: the salt is missing while insights data exists");
            return null;
        }

        return Create();
    }

    /// <summary>
    /// The user's action "start a new salt": replaces a missing or unreadable salt, which shows as a break through <c>saltId</c>. A
    /// readable salt stays.
    /// </summary>
    public ProjectHasher? StartNew()
    {
        var state = Read(out var hasher);
        if (state == SaltState.Ok)
        {
            return hasher;
        }

        if (state == SaltState.Unreadable)
        {
            fs.File.Delete(SaltPath);
        }

        return Create();
    }

    /// <summary>Deletes the temp files that a crash left; they are no data and no salt.</summary>
    public void DeleteLeftoverTemps() => InsightsFiles.DeleteSaltTemps(fs, logger, Folder);

    private ProjectHasher? Create()
    {
        if (!InsightsFiles.TryCreateRestrictedFolder(fs, logger, access, Folder))
        {
            return null;
        }

        var text = SnapshotJson.Serialize(new SaltFile(
            Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)),
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            CurrentSchemaVersion));

        var temp = $"{SaltPath}.{Guid.NewGuid():N}{OwnInsightsFiles.TempSuffix}";
        using (var stream = fs.FileStream.New(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write(Encoding.UTF8.GetBytes(text));
            stream.Flush(flushToDisk: true);
        }

        InsightsFiles.SetAside(fs, logger, SaltPath, OwnInsightsFiles.Salt);
        try
        {
            fs.File.Move(temp, SaltPath, overwrite: false);
        }
        catch (IOException)
        {
            // Another writer was first: its salt is the salt.
            fs.File.Delete(temp);
        }

        return Read(out var hasher) == SaltState.Ok ? hasher : null;
    }

    /// <summary>A salt file that is provably somebody else's counts as missing: it is renamed aside before a new one is written.</summary>
    private SaltState Read(out ProjectHasher? hasher)
    {
        hasher = null;
        if (fs.Directory.Exists(SaltPath) || !fs.File.Exists(SaltPath) || InsightsFiles.IsForeign(fs, SaltPath, OwnInsightsFiles.Salt))
        {
            return SaltState.Missing;
        }

        try
        {
            var file = JsonSerializer.Deserialize<SaltFile>(fs.File.ReadAllText(SaltPath), SnapshotJson.Options);
            if (file is not { SchemaVersion: CurrentSchemaVersion, SaltId.Length: > 0, Salt.Length: > 0 })
            {
                return SaltState.Unreadable;
            }

            hasher = new ProjectHasher(file.SaltId, Convert.FromBase64String(file.Salt));
            return SaltState.Ok;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException)
        {
            return SaltState.Unreadable;
        }
    }

    private sealed record SaltFile(string SaltId, string Salt, int SchemaVersion);
}
