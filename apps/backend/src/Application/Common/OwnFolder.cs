using System;
using System.Collections.Generic;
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

    /// <summary>Nothing exists there yet, and the first existing ancestor is own.</summary>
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
    public static OwnFolderResult? CheckInput(string? value) => throw new NotImplementedException();

    /// <summary>The result for one observation. A null <paramref name="profileFinalPath"/> means the profile could not be resolved.</summary>
    public static OwnFolderResult Classify(
        OwnFolderObservation folder,
        string? profileFinalPath,
        string? userSid,
        bool tokenHoldsAdministrators) => throw new NotImplementedException();

    /// <summary>True when the token has the Administrators SID enabled or deny-only (never <c>IsInRole</c>, which ignores deny-only).</summary>
    public static bool HoldsAdministrators(IEnumerable<Claim> claims) => throw new NotImplementedException();

    /// <summary>A configured folder is used only for these results (the hard limit).</summary>
    public static bool AcceptedWhenConfigured(OwnFolderResult result) => throw new NotImplementedException();

    /// <summary>A folder that is resolved, not configured, raises the source folder flag for every result except these.</summary>
    public static bool RaisesFlag(OwnFolderResult result) => throw new NotImplementedException();
}
