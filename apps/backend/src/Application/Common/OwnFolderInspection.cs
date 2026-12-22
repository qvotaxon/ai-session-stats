namespace SessionInsights.Application.Common;

/// <summary>
/// What the own-folder check says about one folder, and the final path of that folder itself (issue #657). The final path is the GUID
/// final path of the folder the check opened, and is set only when the profile was resolved, the folder itself was opened and it is on a
/// local fixed volume. It is null for a missing folder (also below a folder of the user), for a folder that could not be opened, and for
/// a network location; the confirmation hash is built from it, never from a configuration string. It stays inside this record:
/// <see cref="ToString"/> prints neither the path nor anything else of the folder.
/// </summary>
/// <param name="Kind">The kind the check gave.</param>
/// <param name="FinalPath">The GUID final path of the folder itself, or null.</param>
/// <param name="ProfileUnresolved">The profile of the Windows token could not be resolved, so every folder reads as not local.</param>
public sealed record OwnFolderInspection(OwnFolderResult Kind, string? FinalPath = null, bool ProfileUnresolved = false)
{
    /// <summary>The inspection for one observation and the result that <see cref="OwnFolderRules.Classify"/> gave for it, as <paramref name="kind"/>.</summary>
    public static OwnFolderInspection From(OwnFolderObservation observation, string? profileFinalPath, OwnFolderResult kind)
    {
        var finalPath = profileFinalPath is not null
            && observation is { Entry: OwnFolderEntry.Opened, LocalFixed: true, FinalPath: { Length: > 0 } path }
            ? path
            : null;
        return new OwnFolderInspection(kind, finalPath, profileFinalPath is null);
    }

    /// <summary>Fixed kinds only: no path, user name or SID.</summary>
    public override string ToString() => $"OwnFolderInspection {{ Kind = {Kind}, HasFinalPath = {FinalPath is not null} }}";
}
