using SessionInsights.Application.Notifications;

namespace SessionInsights.Infrastructure.Notifications;

/// <summary>Notifications are off until the user turns them on. The stored switch replaces this default in a later step.</summary>
internal sealed class DefaultNotificationSettings : INotificationSettings
{
    public bool Enabled => false;
}
