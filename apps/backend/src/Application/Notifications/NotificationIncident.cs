using System;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using SessionInsights.Domain.Sessions;

namespace SessionInsights.Application.Notifications;

/// <summary>Limits on what a pending incident may carry to the tray (ADR-0022: the toast payload is a label, a source and fixed text).</summary>
public static class NotificationLimits
{
    public const int MaxLabelLength = 64;
}

/// <summary>The closed list of notification kinds. The wire value is the toast group.</summary>
public enum NotificationKind
{
    DiskWatcher,
    SessionWaiting,
}

/// <summary>
/// An allow-listed dashboard page. Only typed values exist, so a free string can never become a page: a session page is built from a
/// <see cref="Guid"/>, never from a path or a title.
/// </summary>
public sealed record NotificationPage
{
    public static readonly NotificationPage Sessions = new("sessions");
    public static readonly NotificationPage Settings = new("settings");
    public static readonly NotificationPage Changelog = new("changelog");

    private readonly string wire;

    private NotificationPage(string wire) => this.wire = wire;

    public static NotificationPage ForSession(Guid sessionId) => new("session/" + sessionId.ToString("D"));

    public string ToWire() => wire;
}

/// <summary>A pending incident. The id is only used by the tray as the toast tag. There is deliberately no title and no content.</summary>
public sealed record NotificationIncident(Guid Id, NotificationKind Kind, string Label, SessionSource Source, NotificationPage Page);

/// <summary>Where pending incidents come from. The disk watcher (#349) and the waiting-session threshold (#408) provide the real sources.</summary>
public interface INotificationIncidentSource
{
    ValueTask<IReadOnlyList<NotificationIncident>> GetPendingAsync(CancellationToken cancellationToken);
}

/// <summary>The global notifications switch. Off unless the user turned it on.</summary>
public interface INotificationSettings
{
    bool Enabled { get; }
}
