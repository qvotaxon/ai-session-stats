using System;
using SessionInsights.Domain.Sessions;

namespace SessionInsights.Application.Sessions;

/// <summary>Turns the timeline of a session into what the API returns. Reply time is worked out here, at read time, and kept nowhere.</summary>
public static class SessionPromptsComposer
{
    public static SessionPromptsDto Compose(Session session, TimeZoneInfo zone) => throw new NotImplementedException();
}
