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
/// Persists the global notifications switch in notifications.json under the data root. The file holds the switch and nothing else.
/// A missing, corrupt or unreadable file means off: notifications never turn on by accident.
/// </summary>
internal sealed class NotificationSettingsStore : INotificationSettings, INotificationSettingsWriter
{
    private sealed record NotificationsFile(bool? Enabled);

    private static readonly JsonSerializerOptions FileOptions = new(JsonSerializerDefaults.Web);

    private readonly IFileSystem fs;
    private readonly ILogger<NotificationSettingsStore> logger;
    private readonly string path;
    private readonly Lock gate = new();
    private bool enabled;

    public NotificationSettingsStore(IFileSystem fs, IOptions<SessionInsightsOptions> options, ILogger<NotificationSettingsStore> logger)
    {
        this.fs = fs;
        this.logger = logger;
        path = fs.Path.Combine(options.Value.ResolveDataRoot(), "notifications.json");
        Load();
    }

    public bool Enabled
    {
        get
        {
            lock (gate)
            {
                return enabled;
            }
        }
    }

    public void SetEnabled(bool value)
    {
        lock (gate)
        {
            fs.Directory.CreateDirectory(fs.Path.GetDirectoryName(path)!);
            fs.File.WriteAllText(path, JsonSerializer.Serialize(new NotificationsFile(value), FileOptions));
            enabled = value;
        }
    }

    private void Load()
    {
        try
        {
            if (!fs.File.Exists(path))
            {
                return;
            }

            enabled = JsonSerializer.Deserialize<NotificationsFile>(fs.File.ReadAllText(path), FileOptions)?.Enabled == true;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // No exception object: a file exception names the file path, which holds the user name (ADR-0008).
            logger.LogWarning("Could not load the notifications settings file; notifications stay off ({ExceptionType})", ex.GetType().Name);
        }
    }
}
