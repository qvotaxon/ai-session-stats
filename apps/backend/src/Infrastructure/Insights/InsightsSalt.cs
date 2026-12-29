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
/// automatically. Nothing is deleted here. A caller holds the lock of a given kind.
/// </summary>
internal sealed class InsightsSalt(
    IFileSystem fs, IOptions<SessionInsightsOptions> options, ISnapshotFolderAccess access, ILogger<InsightsSalt> logger) : IInsightsSalt
{
    private const int CurrentSchemaVersion = 1;
    private const string OutcomesFolderName = "outcomes";
    private const string DatabaseFileName = "insights.db";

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

        if (HoldsInsightsData())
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
    public void DeleteLeftoverTemps()
    {
        if (!fs.Directory.Exists(Folder))
        {
            return;
        }

        foreach (var path in fs.Directory.GetFiles(Folder).Where(p => OwnInsightsFiles.SaltTemp().IsMatch(fs.Path.GetFileName(p))))
        {
            try
            {
                if (!InsightsFiles.IsForeign(fs, path, OwnInsightsFiles.Salt))
                {
                    fs.File.Delete(path);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("A temp file of the salt could not be deleted ({ExceptionType})", ex.GetType().Name);
            }
        }
    }

    private ProjectHasher? Create()
    {
        fs.Directory.CreateDirectory(Folder);
        if (!access.TryRestrictToCurrentUser(Folder))
        {
            if (!fs.Directory.EnumerateFileSystemEntries(Folder).Any())
            {
                fs.Directory.Delete(Folder);
            }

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

    /// <summary>
    /// A month file or temp file in <c>prompts</c> or <c>outcomes</c>, the database with its side files, or a renamed-aside copy of
    /// it. Watermarks, markers, lock files and a leftover salt temp file are not data, and neither is somebody else's file.
    /// </summary>
    private bool HoldsInsightsData()
    {
        if (HoldsMonthFiles(OwnInsightsFiles.PromptsFolderName, OwnInsightsFiles.PromptMonth)
            || HoldsMonthFiles(OutcomesFolderName, OwnInsightsFiles.OutcomeMonth))
        {
            return true;
        }

        return fs.Directory.Exists(Folder)
            && fs.Directory.GetFiles(Folder)
                .Select(fs.Path.GetFileName)
                .Any(name => name!.StartsWith(DatabaseFileName, StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith("insights.corrupt-", StringComparison.OrdinalIgnoreCase));
    }

    private bool HoldsMonthFiles(string folderName, OwnSnapshotFiles.Kind kind)
    {
        var folder = fs.Path.Combine(root, folderName);
        return fs.Directory.Exists(folder)
            && fs.Directory.GetFiles(folder).Any(path =>
                (OwnInsightsFiles.IsMonthFile(fs.Path.GetFileName(path)) || OwnInsightsFiles.IsMonthTempFile(fs.Path.GetFileName(path)))
                && !InsightsFiles.IsForeign(fs, path, kind));
    }

    private sealed record SaltFile(string SaltId, string Salt, int SchemaVersion);
}
