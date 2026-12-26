using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;

namespace SessionInsights.Application.Common;

/// <summary>What the own-folder check says about one folder (issue #511). Fixed kinds only: never a path, user name or SID.</summary>
public enum OwnFolderResult
{
    /// <summary>Inside the user's profile and owned by the user, or by Administrators while the token holds that group.</summary>
    Own,

    /// <summary>The value is not a full path of a drive, or it names a device, a stream or a drive-relative path.</summary>
    NotFullyQualified,

    /// <summary>Not on a local fixed drive, or it could not be opened or resolved, or a link is in the way.</summary>
    NotLocal,

    /// <summary>On a local fixed drive, owned by the user, but outside the user's profile.</summary>
    OutsideProfile,

    /// <summary>Owned by another user or group.</summary>
    OtherOwner,

    /// <summary>The owner could not be read.</summary>
    OwnerUnknown,

    /// <summary>Nothing exists there yet, and the first existing ancestor is own or is the token's profile folder itself, whoever owns that (issue #751).</summary>
    Missing,
}

/// <summary>How far a folder could be reached.</summary>
public enum OwnFolderEntry
{
    /// <summary>Opened, with its final path, drive type and owner read from the handle.</summary>
    Opened,

    /// <summary>No entry at all (not found, and no link either); the nearest existing ancestor says the rest.</summary>
    NoEntry,

    /// <summary>An entry exists but could not be opened or resolved, or a dangling link.</summary>
    Unopenable,

    /// <summary>An entry that is itself a reparse point (only used for the first existing ancestor of a missing folder).</summary>
    ReparsePoint,
}

/// <summary>What the probe saw. <paramref name="FinalPath"/> is the GUID final path; <paramref name="OwnerSid"/> is null when unreadable.</summary>
public sealed record OwnFolderObservation(
    OwnFolderEntry Entry,
    string? FinalPath = null,
    bool LocalFixed = false,
    string? OwnerSid = null,
    OwnFolderObservation? FirstExistingAncestor = null);

/// <summary>The pure rules of the own-folder check; the disk is read by the probe in Infrastructure.</summary>
public static class OwnFolderRules
{
    public const string AdministratorsSid = "S-1-5-32-544";

    /// <summary>Null when the value passes the input rules; otherwise the refusal. Runs before any disk access.</summary>
    public static OwnFolderResult? CheckInput(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return OwnFolderResult.NotFullyQualified;
        }

        if (value.Contains("GLOBALROOT", StringComparison.OrdinalIgnoreCase))
        {
            return OwnFolderResult.NotFullyQualified;
        }

        var slashes = value.Replace('/', '\\');
        if (slashes.StartsWith(@"\\?\", StringComparison.Ordinal) || slashes.StartsWith(@"\\.\", StringComparison.Ordinal)
            || slashes.StartsWith(@"\??\", StringComparison.Ordinal))
        {
            return OwnFolderResult.NotFullyQualified;
        }

        if (slashes.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return OwnFolderResult.NotLocal;
        }

        var driveRooted = value.Length >= 3 && char.IsAsciiLetter(value[0]) && value[1] == ':' && (value[2] == '\\' || value[2] == '/');
        if (!driveRooted)
        {
            return OwnFolderResult.NotFullyQualified;
        }

        return value.IndexOf(':', 2) >= 0 ? OwnFolderResult.NotFullyQualified : null;
    }

    /// <summary>The result for one observation. A null <paramref name="profileFinalPath"/> means the profile could not be resolved.</summary>
    public static OwnFolderResult Classify(
        OwnFolderObservation folder,
        string? profileFinalPath,
        string? userSid,
        bool tokenHoldsAdministrators)
    {
        if (profileFinalPath is null)
        {
            return OwnFolderResult.NotLocal;
        }

        switch (folder.Entry)
        {
            case OwnFolderEntry.Opened:
                return ClassifyOpened(folder, profileFinalPath, userSid, tokenHoldsAdministrators);
            case OwnFolderEntry.NoEntry:
                // Missing only below an existing, non-link ancestor that is own or the profile folder itself; never below a link or an unopenable entry.
                if (folder.FirstExistingAncestor is not { Entry: OwnFolderEntry.Opened } ancestor)
                {
                    return OwnFolderResult.NotLocal;
                }

                // Directly below the profile nothing exists that could be someone else's, whoever owns the profile folder (issue #751).
                if (ancestor is { LocalFixed: true, FinalPath: { } at, OwnerSid: not null }
                    && IsUnder(at, profileFinalPath) && IsUnder(profileFinalPath, at))
                {
                    return OwnFolderResult.Missing;
                }

                var inherited = ClassifyOpened(ancestor, profileFinalPath, userSid, tokenHoldsAdministrators);
                return inherited == OwnFolderResult.Own ? OwnFolderResult.Missing : inherited;
            default:
                return OwnFolderResult.NotLocal;
        }
    }

    private static OwnFolderResult ClassifyOpened(OwnFolderObservation folder, string profileFinalPath, string? userSid, bool administrators)
    {
        if (folder.FinalPath is null || !folder.LocalFixed)
        {
            return OwnFolderResult.NotLocal;
        }

        var owner = folder.OwnerSid;
        var ownedByUser = owner is not null && userSid is not null && string.Equals(owner, userSid, StringComparison.OrdinalIgnoreCase);
        if (!IsUnder(folder.FinalPath, profileFinalPath))
        {
            if (owner is null)
            {
                return OwnFolderResult.OwnerUnknown;
            }

            return ownedByUser ? OwnFolderResult.OutsideProfile : OwnFolderResult.OtherOwner;
        }

        if (owner is null)
        {
            return OwnFolderResult.OwnerUnknown;
        }

        var ownedByAdministrators = administrators && string.Equals(owner, AdministratorsSid, StringComparison.OrdinalIgnoreCase);
        return ownedByUser || ownedByAdministrators ? OwnFolderResult.Own : OwnFolderResult.OtherOwner;
    }

    private static bool IsUnder(string path, string folder)
    {
        var inner = Segments(path);
        var outer = Segments(folder);
        if (inner is null || outer is null || outer.Count == 0 || inner.Count < outer.Count)
        {
            return false;
        }

        for (var i = 0; i < outer.Count; i++)
        {
            if (!string.Equals(inner[i], outer[i], StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The path split into segments with <c>.</c> and <c>..</c> resolved; null when <c>..</c> climbs above the first segment.</summary>
    private static List<string>? Segments(string path)
    {
        var result = new List<string>();
        var trimmed = path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;
        foreach (var segment in trimmed.Split('\\', '/'))
        {
            if (segment.Length == 0 || segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (result.Count == 0)
                {
                    return null;
                }

                result.RemoveAt(result.Count - 1);
                continue;
            }

            result.Add(segment);
        }

        return result;
    }

    /// <summary>True when the token has the Administrators SID enabled or deny-only (never <c>IsInRole</c>, which ignores deny-only).</summary>
    public static bool HoldsAdministrators(IEnumerable<Claim> claims) =>
        claims.Any(c => (c.Type == ClaimTypes.GroupSid || c.Type == ClaimTypes.DenyOnlySid)
            && string.Equals(c.Value, AdministratorsSid, StringComparison.OrdinalIgnoreCase));

    /// <summary>A configured folder is used only for these results (the hard limit).</summary>
    public static bool AcceptedWhenConfigured(OwnFolderResult result) => result is OwnFolderResult.Own or OwnFolderResult.Missing;

    /// <summary>
    /// An inherited CLAUDE_CONFIG_DIR or COPILOT_HOME is used only for the results that do not raise the folder flag (issue #658): it is
    /// refused for exactly what raises the flag. An own folder outside the profile on a local fixed drive stays accepted.
    /// </summary>
    public static bool AcceptedWhenInherited(OwnFolderResult result) => !RaisesFlag(result);

    /// <summary>A folder that is resolved, not configured, raises the source folder flag for every result except these.</summary>
    public static bool RaisesFlag(OwnFolderResult result) =>
        result is not (OwnFolderResult.Own or OwnFolderResult.Missing or OwnFolderResult.OutsideProfile);
}
