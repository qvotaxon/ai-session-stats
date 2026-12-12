using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Mediator;
using SessionInsights.Application.Sessions;

namespace SessionInsights.Application.Notifications;

public sealed record GetPendingNotificationsQuery : IQuery<PendingNotificationsDto>;

public sealed record PendingIncidentDto(string Id, string Kind, string Label, string Source, string Page);

public sealed record PendingNotificationsDto(bool Enabled, IReadOnlyList<PendingIncidentDto> Incidents);

public sealed class GetPendingNotificationsQueryHandler(INotificationIncidentSource source, INotificationSettings settings)
    : IQueryHandler<GetPendingNotificationsQuery, PendingNotificationsDto>
{
    public async ValueTask<PendingNotificationsDto> Handle(GetPendingNotificationsQuery query, CancellationToken cancellationToken)
    {
        if (!settings.Enabled)
        {
            return new PendingNotificationsDto(false, []);
        }

        var incidents = await source.GetPendingAsync(cancellationToken);
        return new PendingNotificationsDto(true, [.. incidents.Select(ToDto)]);
    }

    private static PendingIncidentDto ToDto(NotificationIncident incident) => new(
        incident.Id.ToString("D"),
        incident.Kind.ToWire(),
        Truncate(incident.Label),
        incident.Source.ToWire(),
        incident.Page.ToWire());

    // The cap counts UTF-16 characters, as the tray does. A cut that would leave only the first half of a surrogate pair drops that half.
    private static string Truncate(string label)
    {
        if (label.Length <= NotificationLimits.MaxLabelLength)
        {
            return label;
        }

        var length = char.IsHighSurrogate(label[NotificationLimits.MaxLabelLength - 1])
            ? NotificationLimits.MaxLabelLength - 1
            : NotificationLimits.MaxLabelLength;
        return label[..length];
    }
}
