using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Notifications;

namespace SessionInsights.Infrastructure.Notifications;

/// <summary>No incident source exists yet (#349 and #408 add them), so nothing is ever pending.</summary>
internal sealed class NullNotificationIncidentSource : INotificationIncidentSource
{
    public ValueTask<IReadOnlyList<NotificationIncident>> GetPendingAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<NotificationIncident>>([]);
}
