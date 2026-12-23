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
}
