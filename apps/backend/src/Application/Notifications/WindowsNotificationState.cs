using System;

namespace SessionInsights.Application.Notifications;

/// <summary>
/// What Windows says about showing this app's notifications, as reported by the tray. A closed list: anything the tray (or
/// anything else) wrote that is not one of these values is <see cref="Unknown"/>.
/// </summary>
public enum WindowsNotificationState
{
    Unknown,
    Enabled,
    DisabledForApplication,
    DisabledForUser,
    DisabledByGroupPolicy,
    DisabledByManifest,
    NotRegistered,
}

public static class WindowsNotificationStateExtensions
{
    /// <summary>The wire value of the settings read. It comes from this table, never from text that was read from a file.</summary>
    public static string ToWire(this WindowsNotificationState state) => state switch
    {
        WindowsNotificationState.Unknown => "unknown",
        WindowsNotificationState.Enabled => "enabled",
        WindowsNotificationState.DisabledForApplication => "disabled-for-application",
        WindowsNotificationState.DisabledForUser => "disabled-for-user",
        WindowsNotificationState.DisabledByGroupPolicy => "disabled-by-group-policy",
        WindowsNotificationState.DisabledByManifest => "disabled-by-manifest",
        WindowsNotificationState.NotRegistered => "not-registered",
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown Windows notification state."),
    };
}

/// <summary>The Windows state of the notifications. Read-only; the tray is the only writer and the server never writes it.</summary>
public interface IWindowsNotificationStateReader
{
    /// <summary>The current state, or <see cref="WindowsNotificationState.Unknown"/> when it cannot be established. Never throws.</summary>
    WindowsNotificationState Read();
}
