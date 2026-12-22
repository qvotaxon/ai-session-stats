using System.Collections.Generic;

namespace SessionInsights.Application.Snapshots;

/// <summary>
/// What the own-sessions confirmation needs now (issue #657), for the consent screens. Fixed kinds only: no path, user name, SID or hash.
/// </summary>
/// <param name="FlagRaised">A source folder flag is raised, so a <c>usage-history</c> give needs the confirmation.</param>
/// <param name="Confirmable">Every raised folder can be confirmed. False for a network location, a folder that cannot be opened, a missing folder below a folder owned by someone else, an unresolved user profile or a reading that failed: no box can be shown. A change of the folder setting can resolve a network location, an entry that cannot be opened by that setting and a folder below another owner's folder; it cannot resolve an unresolved user profile, and a failed reading may resolve on a later reading.</param>
/// <param name="CoveredByLatestGive">The flag is raised and the latest <c>usage-history</c> give covers every raised folder. False when no flag is raised. Writing is paused when the state is given, <see cref="FlagRaised"/> is true and this is false.</param>
/// <param name="RaisedKinds">The raised kinds per source that a confirmation must name; empty when none is raised or when the reading failed.</param>
public sealed record OwnSessionsStatus(bool FlagRaised, bool Confirmable, bool CoveredByLatestGive, IReadOnlyList<ConfirmedKind> RaisedKinds);

/// <summary>Reads the own-sessions status. Read-only: it creates no file and no folder.</summary>
public interface IOwnSessionsStatus
{
    OwnSessionsStatus Read();
}
