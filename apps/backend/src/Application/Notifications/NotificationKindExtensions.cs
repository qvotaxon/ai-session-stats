using System;

namespace SessionInsights.Application.Notifications;

public static class NotificationKindExtensions
{
    public static string ToWire(this NotificationKind kind) => kind switch
    {
        NotificationKind.DiskWatcher => "disk-watcher",
        NotificationKind.SessionWaiting => "session-waiting",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown notification kind."),
    };
}
