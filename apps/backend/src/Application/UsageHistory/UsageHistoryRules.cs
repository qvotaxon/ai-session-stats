using System;
using System.Collections.Generic;
using System.Linq;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Application.UsageHistory;

/// <summary>The rules that compose the usage history answer (#554). Pure: facts in, a DTO out.</summary>
public static class UsageHistoryRules
{
    public static UsageHistoryDto Compose(UsageHistoryInputs inputs, ConsentCatalogue catalogue)
    {
        var facts = inputs.Facts;
        var status = UsageHistoryStatus.From(inputs.UsageHistory, inputs.MarkerBefore, inputs.MarkerAfter, inputs.Read?.Health, inputs.HeldSessions);
        var pending = status.ClearPending;
        var projectKey = ProjectKeyOf(facts.SaltExists, inputs.ProjectHasherAvailable);

        // While a Clear is not finished the answer holds no figure and no name (ADR-0008, #639), whichever read saw the marker.
        return new UsageHistoryDto(
            ConsentLabels.Of(inputs.UsageHistory),
            ConsentLabels.Of(inputs.AgentNames),
            new ConsentTextVersionsDto(catalogue.CurrentVersion(ConsentKinds.UsageHistory), ConsentRules.TextVersion(facts.UsageHistoryAnswers)),
            new ConsentTextVersionsDto(catalogue.CurrentVersion(ConsentKinds.AgentNames), AgentNamesGivenVersion(facts)),
            pending,
            status.StoreUnreadable,
            // Only while the permission is given: without it nothing is stored that could wait for the list.
            !pending && inputs.ExcludedSessionsUnreadable
                && inputs.UsageHistory is ConsentState.Given or ConsentState.NewTextPending or ConsentState.NewTextDeclined,
            pending ? null : status.HeldSessions,
            projectKey,
            pending ? null : SummaryOf(inputs.Read, facts),
            pending ? null : [.. facts.AsideFiles.OrderBy(file => file.Name, StringComparer.Ordinal).Select(file => new AsideConsentFileDto(file.Name, file.Bytes))],
            facts.DataFolder,
            FolderFlagsOf(facts.FolderFlags),
            new UsageHistoryActionsDto(ClearAvailability(pending, facts), NewProjectKeyAvailability(inputs, pending, projectKey)));
    }

    private static string ProjectKeyOf(bool saltExists, bool hasherAvailable) =>
        !saltExists ? "missing" : hasherAvailable ? "present" : "unreadable";

    /// <summary>The text version of the latest give of <c>agent-names</c>; answers from before the latest history withdrawal do not count.</summary>
    private static int? AgentNamesGivenVersion(UsageHistoryFileFacts facts)
    {
        var answers = facts.AgentNamesAnswers;
        if (ConsentRules.WithdrawnAt(facts.UsageHistoryAnswers) is { } withdrawn)
        {
            answers = [.. answers.Where(answer => answer.At > withdrawn)];
        }

        return ConsentRules.TextVersion(answers);
    }

    private static UsageHistorySummaryDto SummaryOf(SnapshotRead? read, UsageHistoryFileFacts facts)
    {
        if (read is null)
        {
            return new UsageHistorySummaryDto(null, null, null, facts.StoreBytes, facts.NamesHeld, null);
        }

        var days = read.Rows.Select(row => row.Day).ToList();
        return new UsageHistorySummaryDto(
            days.Select(day => (day.Year, day.Month)).Distinct().Count(),
            days.Count == 0 ? null : days.Min(),
            read.Rows.Count,
            facts.StoreBytes,
            facts.NamesHeld,
            read.Names.Count);
    }

    private static FolderFlagsDto FolderFlagsOf(FolderFlags flags) => new(
        flags.DataRootConfigured,
        flags.DataRootSynchronised,
        flags.DataRootNetwork,
        flags.SourceOrConfigFolderConfigured,
        flags.ProcessUserDiffersFromSourceOwner,
        flags.NeedsOwnSessionsConfirmation);

    /// <summary>
    /// The rule of <c>ClearProcedure.Run</c>, repeated: while the latest non-decline answer is a <c>give</c>, a Clear always runs.
    /// Unavailable only when it would delete nothing and record nothing.
    /// </summary>
    private static ActionAvailabilityDto ClearAvailability(bool pending, UsageHistoryFileFacts facts)
    {
        var available = new ActionAvailabilityDto(true, null);
        var nothing = new ActionAvailabilityDto(false, UsageHistoryCodes.NothingToClear);
        if (pending)
        {
            return available;
        }

        var latest = facts.UsageHistoryAnswers.LastOrDefault(answer => answer.Action != ConsentAction.Decline)?.Action;
        if (latest == ConsentAction.Withdraw)
        {
            // A key for confirmed folders that is left, or files that cannot be listed, are something a Clear can still act on (#924).
            return !facts.SnapshotsFolderExists && facts.AsideFiles.Count == 0 && !facts.FolderKeyExists && !facts.HeldUnknown
                ? nothing
                : available;
        }

        return !facts.SnapshotsFolderExists && latest != ConsentAction.Give ? nothing : available;
    }

    /// <summary>The refusals of the store, in its own order; <c>available: true</c> is no promise (the write can still fail).</summary>
    private static ActionAvailabilityDto NewProjectKeyAvailability(UsageHistoryInputs inputs, bool pending, string projectKey)
    {
        var reason = !inputs.GateGiven ? UsageHistoryCodes.HistoryNotRecording
            : pending ? UsageHistoryCodes.ClearNotFinished
            : projectKey == "present" ? UsageHistoryCodes.ProjectKeyPresent
            : projectKey == "unreadable" ? UsageHistoryCodes.ProjectKeyUnreadable
            : inputs.ClearedAt?.State == ClearedAtState.Unreadable ? UsageHistoryCodes.ClearTimeUnreadable
            : null;
        return new ActionAvailabilityDto(reason is null, reason);
    }
}

/// <summary>What a DELETE answers: a <see cref="Result"/> (200), or a <see cref="Code"/> with its <see cref="Detail"/> (409).</summary>
public sealed record ClearAnswer(string? Result, string? Code, string? Detail)
{
    public const string WithdrawalNotFinishedDetail =
        "Your permission is withdrawn, but not everything is deleted yet. Choose Clear to try again. "
        + "Session Insights also tries again at its next start.";

    /// <summary>
    /// Whether the latest non-decline <c>usage-history</c> answer is a <c>withdraw</c>: the predicate of <c>ClearProcedure</c> branch (a).
    /// Not the consent state (a later decline changes it) and not the time of the latest withdraw (a later give leaves it set).
    /// </summary>
    public static bool WithdrawalRecorded(IReadOnlyList<ConsentAnswer> usageHistoryAnswers) =>
        usageHistoryAnswers.LastOrDefault(answer => answer.Action != ConsentAction.Decline)?.Action == ConsentAction.Withdraw;

    /// <summary>
    /// Maps a Clear to its answer. A recorded withdrawal wins over the marker: branch (a) runs whenever it holds, so a failure then
    /// belongs to the withdrawal's deletes. Without one, any marker reading but <c>Missing</c>, and a null reading, mean not finished.
    /// </summary>
    public static ClearAnswer From(ClearResult result, ClearMarkerRead? markerAfter, bool withdrawalRecorded)
    {
        switch (result)
        {
            case ClearResult.Done:
                return new ClearAnswer("done", null, null);
            case ClearResult.DoneWithoutAccessRule:
                return new ClearAnswer("done-without-access-rule", null, null);
            case ClearResult.NothingToClear:
                return new ClearAnswer(UsageHistoryCodes.NothingToClear, null, null);
            case ClearResult.Failed when withdrawalRecorded:
                return new ClearAnswer(null, UsageHistoryCodes.WithdrawalNotFinished, WithdrawalNotFinishedDetail);
            case ClearResult.Failed when markerAfter is null || markerAfter.State != ClearMarkerState.Missing:
                return new ClearAnswer(null, UsageHistoryCodes.ClearNotFinished, "The Clear is not finished.");
            case ClearResult.Failed:
                return new ClearAnswer(null, UsageHistoryCodes.ClearFailed, "Nothing was cleared. A file could not be changed.");
            default:
                throw new ArgumentOutOfRangeException(nameof(result));
        }
    }
}

/// <summary>What a POST of the new project key answers: a <see cref="Result"/> (200), or a <see cref="Code"/> with its <see cref="Detail"/> (409).</summary>
public sealed record ProjectKeyAnswer(string? Result, string? Code, string? Detail)
{
    /// <summary>
    /// Maps the store's eight results (D15). <c>NotGiven</c> is also what the store returns while writing is paused, so its code says "not
    /// recording", which is true in both cases. An unreadable key is a refusal here: the action for it is not this endpoint's.
    /// </summary>
    public static ProjectKeyAnswer From(NewProjectKeyResult result) => result switch
    {
        NewProjectKeyResult.Created => new ProjectKeyAnswer("created", null, null),
        NewProjectKeyResult.NotGiven => Refused(UsageHistoryCodes.HistoryNotRecording, "Usage history is not being recorded, so no project key can be started."),
        NewProjectKeyResult.ClearPending => Refused(UsageHistoryCodes.ClearNotFinished, "The Clear is not finished."),
        NewProjectKeyResult.SaltPresent => Refused(UsageHistoryCodes.ProjectKeyPresent, "There is already a project key."),
        NewProjectKeyResult.SaltUnreadable => Refused(UsageHistoryCodes.ProjectKeyUnreadable, "The project key cannot be read, so no new key is started."),
        NewProjectKeyResult.WatermarkUnreadable => Refused(UsageHistoryCodes.ClearTimeUnreadable, "The time of the last Clear cannot be read, so no new key is started."),
        NewProjectKeyResult.FolderNotRestricted => Refused(UsageHistoryCodes.FolderNotRestricted, "The usage history folder could not be limited to your user account."),
        NewProjectKeyResult.Failed => Refused(UsageHistoryCodes.ProjectKeyFailed, "A file could not be written. No project key was started; trying again is safe."),
        _ => throw new ArgumentOutOfRangeException(nameof(result)),
    };

    private static ProjectKeyAnswer Refused(string code, string detail) => new(null, code, detail);
}
