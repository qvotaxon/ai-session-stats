using System;
using System.IO;
using System.IO.Abstractions;
using System.Text.Json;
using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Notifications;

namespace SessionInsights.Infrastructure.Notifications;

/// <summary>
/// Reads notifications-state.json under the data root, which the tray writes with the Windows state of the notifications and nothing
/// else. The file comes from another process, so it is input, not configuration: it is size-bounded, strictly shaped, mapped to the
/// closed <see cref="WindowsNotificationState"/> list and trusted only while it is fresh (by its last write time). Any failure maps to
/// <see cref="WindowsNotificationState.Unknown"/>. Nothing from the file is ever returned or logged.
/// </summary>
internal sealed class WindowsNotificationStateFileReader(
    IFileSystem fs,
    IOptions<SessionInsightsOptions> options,
    TimeProvider clock,
    ILogger<WindowsNotificationStateFileReader> logger) : IWindowsNotificationStateReader
{
    internal const string FileName = "notifications-state.json";
    internal const int MaxFileBytes = 1024;

    // The tray writes the file when the state changes and otherwise about every 30 s (checked on its 15 s probe tick); 60 s is about two write intervals, so a single missed write can already make the file read as stale until the next one.
    private static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(60);

    // Both processes use the machine clock; this only absorbs coarse file timestamps.
    private static readonly TimeSpan MaxClockAhead = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(50);

    private static readonly JsonDocumentOptions Strict = new() { MaxDepth = 4 };

    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];

    public WindowsNotificationState Read()
    {
        try
        {
            var path = fs.Path.Combine(options.Value.ResolveDataRoot(), FileName);
            var info = fs.FileInfo.New(path);
            if (!info.Exists)
            {
                return WindowsNotificationState.Unknown;
            }

            var age = clock.GetUtcNow() - new DateTimeOffset(DateTime.SpecifyKind(info.LastWriteTimeUtc, DateTimeKind.Utc));
            if (age > MaxAge || age < -MaxClockAhead)
            {
                return WindowsNotificationState.Unknown;
            }

            if (info.Length > MaxFileBytes)
            {
                return Reject("is larger than the size limit");
            }

            var content = ReadBounded(path);
            return content is null ? Reject("is larger than the size limit") : Parse(content);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return WindowsNotificationState.Unknown;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Only the exception type is logged: its message can carry a path, and a parse message can carry file content.
            logger.LogWarning("The notifications state file could not be read ({Failure}); the Windows state is reported as unknown", ex.GetType().Name);
            return WindowsNotificationState.Unknown;
        }
    }

    private WindowsNotificationState Reject(string reason)
    {
        logger.LogWarning("The notifications state file {Reason}; the Windows state is reported as unknown", reason);
        return WindowsNotificationState.Unknown;
    }

    /// <summary>Reads at most the size limit, or returns null when the file holds more. Opened so that the tray can replace it meanwhile.</summary>
    private byte[]? ReadBounded(string path)
    {
        try
        {
            return ReadOnce(path);
        }
        catch (Exception ex) when (ex is IOException and not (FileNotFoundException or DirectoryNotFoundException) or UnauthorizedAccessException)
        {
            // A writer may hold the file for a moment; one more try, then give up.
            Thread.Sleep(RetryDelay);
            return ReadOnce(path);
        }
    }

    private byte[]? ReadOnce(string path)
    {
        using var stream = fs.File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var buffer = new byte[MaxFileBytes + 1];
        var total = 0;
        int read;
        while (total < buffer.Length && (read = stream.Read(buffer, total, buffer.Length - total)) > 0)
        {
            total += read;
        }

        return total > MaxFileBytes ? null : buffer.AsSpan(0, total).ToArray();
    }

    private WindowsNotificationState Parse(byte[] content)
    {
        var json = content.AsSpan().StartsWith(Utf8Bom) ? content.AsMemory(Utf8Bom.Length) : content.AsMemory();
        using var document = JsonDocument.Parse(json, Strict);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return Reject("does not hold a JSON object");
        }

        var count = 0;
        var state = WindowsNotificationState.Unknown;
        var valid = false;
        foreach (var property in root.EnumerateObject())
        {
            count++;
            if (property.NameEquals("windowsState") && property.Value.ValueKind == JsonValueKind.String)
            {
                valid = true;
                state = Map(property.Value);
            }
        }

        // Exactly one property, the expected one, holding a string: any other shape is not what the tray writes.
        return valid && count == 1 ? state : Reject("does not have the expected shape");
    }

    private static WindowsNotificationState Map(JsonElement value) => value switch
    {
        _ when value.ValueEquals("Enabled") => WindowsNotificationState.Enabled,
        _ when value.ValueEquals("DisabledForApplication") => WindowsNotificationState.DisabledForApplication,
        _ when value.ValueEquals("DisabledForUser") => WindowsNotificationState.DisabledForUser,
        _ when value.ValueEquals("DisabledByGroupPolicy") => WindowsNotificationState.DisabledByGroupPolicy,
        _ when value.ValueEquals("DisabledByManifest") => WindowsNotificationState.DisabledByManifest,
        _ when value.ValueEquals("NotRegistered") => WindowsNotificationState.NotRegistered,
        _ => WindowsNotificationState.Unknown,
    };
}
