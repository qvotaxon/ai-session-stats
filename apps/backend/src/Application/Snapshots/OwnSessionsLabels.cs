using System;
using SessionInsights.Application.Common;

namespace SessionInsights.Application.Snapshots;

/// <summary>
/// The fixed labels of a source and of a raised folder kind (issues #657 and #555): what a confirmation in <c>consents.json</c> stores, what
/// the start-up error page gives as its reason and what the API answers. One map, so that a stored confirmation keeps matching.
/// </summary>
public static class OwnSessionsLabels
{
    public static string Of(OwnSessionsSource source) => source switch
    {
        OwnSessionsSource.Claude => "claude",
        OwnSessionsSource.Copilot => "copilot",
        _ => throw new ArgumentOutOfRangeException(nameof(source)),
    };

    /// <summary>The label of a refused folder result; <c>Own</c> and <c>Missing</c> are never refused.</summary>
    public static string Of(OwnFolderResult kind) => kind switch
    {
        OwnFolderResult.NotFullyQualified => "not-fully-qualified",
        OwnFolderResult.NotLocal => "not-local",
        OwnFolderResult.OutsideProfile => "outside-profile",
        OwnFolderResult.OtherOwner => "other-owner",
        _ => "owner-unknown",
    };

    public static bool TryParse(string? label, out OwnSessionsSource source)
    {
        foreach (var candidate in Enum.GetValues<OwnSessionsSource>())
        {
            if (string.Equals(Of(candidate), label, StringComparison.Ordinal))
            {
                source = candidate;
                return true;
            }
        }

        source = default;
        return false;
    }

    /// <summary>
    /// Only a kind that raises the flag can be read: <c>Of</c> gives <c>Own</c> and <c>Missing</c> the label of <c>OwnerUnknown</c>,
    /// and a confirmation of a kind that raises nothing is refused.
    /// </summary>
    public static bool TryParse(string? label, out OwnFolderResult kind)
    {
        foreach (var candidate in Enum.GetValues<OwnFolderResult>())
        {
            if (OwnFolderRules.RaisesFlag(candidate) && string.Equals(Of(candidate), label, StringComparison.Ordinal))
            {
                kind = candidate;
                return true;
            }
        }

        kind = default;
        return false;
    }
}
