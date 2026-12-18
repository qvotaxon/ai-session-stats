namespace SessionInsights.Application.Notifications;

/// <summary>The notifications part of the settings read: the global switch and the Windows state, as a wire value of <see cref="WindowsNotificationStateExtensions.ToWire"/>.</summary>
public sealed record NotificationSettingsDto(bool Enabled, string WindowsState);

/// <summary>Stores the global notifications switch. Kept apart from <see cref="INotificationSettings"/> so readers cannot change it.</summary>
public interface INotificationSettingsWriter
{
    void SetEnabled(bool enabled);
}
