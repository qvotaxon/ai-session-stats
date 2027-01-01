using System;
using System.Collections.Generic;
using System.Linq;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Application.UsageHistory;

/// <summary>What the handler reads for one kind.</summary>
public sealed record ConsentKindInputs(ConsentState State, bool PromptAsks, ConsentTextForm Form);

/// <summary>Everything <see cref="ConsentViewRules.Compose"/> needs.</summary>
/// <param name="UsageHistory">The kind <c>usage-history</c>.</param>
/// <param name="AgentNames">The kind <c>agent-names</c>.</param>
/// <param name="OwnSessions">The own-sessions status.</param>
/// <param name="HistoryGiveRecorded">The current record holds a <c>give</c> of <c>usage-history</c>.</param>
/// <param name="FolderFlags">The folder flags, which choose the location variant of the texts.</param>
/// <param name="HistoryWithdrawn">The latest change of <c>usage-history</c> on record, apart from a decline, is a withdrawal.</param>
/// <param name="NamesAnswered">The current record holds a <c>give</c> or a <c>withdraw</c> of <c>agent-names</c>.</param>
public sealed record ConsentViewInputs(
    ConsentKindInputs UsageHistory,
    ConsentKindInputs AgentNames,
    OwnSessionsStatus OwnSessions,
    bool HistoryGiveRecorded,
    FolderFlags FolderFlags,
    bool HistoryWithdrawn = false,
    bool NamesAnswered = false,
    ConsentRecordProblem RecordProblem = ConsentRecordProblem.None,
    bool HistoryStopped = false,
    bool NamesStopped = false,
    bool StartupPending = false,
    bool HistoryHeld = false,
    bool HeldUnknown = false);

/// <summary>The rules that compose the consent view (#555). Pure: facts in, a DTO out.</summary>
public static class ConsentViewRules
{
    /// <summary>What splits the first sentence of <see cref="UsageHistoryMessages.Paused"/> into the banner's title and context.</summary>
    private const string Because = ", because ";

    public static ConsentViewDto Compose(ConsentViewInputs inputs, ConsentCatalogue catalogue)
    {
        var own = inputs.OwnSessions;
        var history = inputs.UsageHistory;

        // While a raised folder cannot be checked no question opens: a give would be refused (#555, Q1).
        var blocked = own.FlagRaised && !own.Confirmable;
        var historyAsks = history.PromptAsks && !blocked;

        // A names question never opens alone in a state where its give would be refused.
        var namesAsks = inputs.AgentNames.PromptAsks && !blocked && (history.State == ConsentState.Given || historyAsks);
        var paused = history.State == ConsentState.Given && own.FlagRaised && !own.CoveredByLatestGive;
        var variant = ConsentTexts.VariantFor(inputs.FolderFlags);

        return new ConsentViewDto(
            KindOf(ConsentKinds.UsageHistory, history, historyAsks, variant, catalogue),
            KindOf(ConsentKinds.AgentNames, inputs.AgentNames, namesAsks, variant, catalogue),
            OwnSessionsOf(inputs, paused, catalogue));
    }

    private static ConsentKindViewDto KindOf(
        string kind, ConsentKindInputs inputs, bool asks, ConsentTextVariant variant, ConsentCatalogue catalogue)
    {
        var version = catalogue.CurrentVersion(kind);
        var revision = catalogue.CurrentRevision(kind);
        var text = ConsentTexts.Get(kind, version, revision, variant, inputs.Form)
            ?? throw new InvalidOperationException("The catalogue names a consent text that does not exist.");

        return new ConsentKindViewDto(
            ConsentLabels.Of(inputs.State),
            asks,
            version,
            revision,
            ConsentLabels.Of(variant),
            ConsentLabels.Of(inputs.Form),
            new ConsentTextDto(
                text.Title,
                text.VersionLabel,
                [.. text.Parts.Select(part => new ConsentTextPartDto(part.Label, part.Text, part.Strong))],
                [.. text.MoreInformation.Select(section => new ConsentTextSectionDto(section.Heading, section.Text))]));
    }

    private static OwnSessionsViewDto OwnSessionsOf(ConsentViewInputs inputs, bool paused, ConsentCatalogue catalogue)
    {
        var own = inputs.OwnSessions;
        var block = own.FlagRaised ? BlockOf(catalogue) : null;

        return new OwnSessionsViewDto(
            own.FlagRaised,
            own.Confirmable,
            paused,
            [.. own.RaisedKinds.Select(raised => new RaisedFolderDto(
                OwnSessionsLabels.Of(raised.Source),
                OwnSessionsLabels.Of(raised.Kind),
                block!.Reasons.Single(reason => reason.Kind == raised.Kind).Text))],
            block is not null && own.Confirmable
                ? new OwnSessionsBlockDto(block.Heading, block.Warning, block.Confirmation, block.Consequence, block.Record)
                : null,
            paused ? BannerOf() : null,
            NoticesOf(inputs, paused));
    }

    /// <summary>The own-sessions block of the current <c>usage-history</c> text.</summary>
    private static OwnSessionsText BlockOf(ConsentCatalogue catalogue)
    {
        var version = catalogue.CurrentVersion(ConsentKinds.UsageHistory);
        var revision = catalogue.CurrentRevision(ConsentKinds.UsageHistory);
        return ConsentTexts.History
            .FirstOrDefault(entry => entry.Kind == ConsentKinds.UsageHistory && entry.Version == version && entry.Revision == revision)
            ?.OwnSessions
            ?? throw new InvalidOperationException("The usage history text has no own-sessions block.");
    }

    private static PausedBannerDto BannerOf()
    {
        var sentence = UsageHistoryMessages.Paused[..UsageHistoryMessages.Paused.IndexOf(". ", StringComparison.Ordinal)] + ".";
        var split = sentence.IndexOf(Because, StringComparison.Ordinal);
        return new PausedBannerDto(sentence[..split], sentence[(split + Because.Length)..]);
    }

    private static List<ConsentNoticeDto> NoticesOf(ConsentViewInputs inputs, bool paused)
    {
        var own = inputs.OwnSessions;
        var notices = new List<ConsentNoticeDto>();
        void Add(bool when, string id, string text)
        {
            if (when)
            {
                notices.Add(new ConsentNoticeDto(id, text));
            }
        }

        var blocked = own.FlagRaised && !own.Confirmable;
        Add(blocked && inputs.UsageHistory.State != ConsentState.Given, "cannot-switch-on", UsageHistoryMessages.CannotSwitchOn);
        Add(blocked, "cannot-check", UsageHistoryMessages.CannotCheck);
        Add(paused, "paused", UsageHistoryMessages.Paused);
        Add(paused && own.Confirmable, "resume", UsageHistoryMessages.Resume);
        Add(paused, "not-while-paused", UsageHistoryMessages.NotWhilePaused);

        // A record that cannot be opened or is newer is not a lost one: its answers count again later (#924).
        var cannotOpen = inputs.RecordProblem == ConsentRecordProblem.CannotOpen;
        var newer = inputs.RecordProblem == ConsentRecordProblem.Newer;
        var kept = cannotOpen || newer;
        Add(cannotOpen, "record-cannot-open", UsageHistoryMessages.RecordCannotOpen);
        Add(newer, "record-newer", UsageHistoryMessages.RecordNewer);

        // A stop is said while the record does not say that the withdrawal was saved; one of the history covers the names.
        Add(
            inputs.HistoryStopped && !inputs.HistoryWithdrawn,
            "withdrawal-not-saved",
            cannotOpen ? UsageHistoryMessages.WithdrawalNotSavedCannotOpen
            : newer ? UsageHistoryMessages.WithdrawalNotSavedNewer
            : UsageHistoryMessages.WithdrawalNotSaved);
        Add(
            inputs.NamesStopped && !inputs.HistoryStopped
                && inputs.AgentNames.State is not (ConsentState.NotAsked or ConsentState.Declined or ConsentState.Withdrawn),
            "names-withdrawal-not-saved",
            cannotOpen ? UsageHistoryMessages.NamesWithdrawalNotSavedCannotOpen
            : newer ? UsageHistoryMessages.NamesWithdrawalNotSavedNewer
            : UsageHistoryMessages.NamesWithdrawalNotSaved);

        Add(inputs.StartupPending && inputs.UsageHistory.State == ConsentState.Given, "restart-needed", UsageHistoryMessages.RestartNeeded);
        Add(inputs.HistoryWithdrawn && inputs.HistoryHeld, "deletion-unfinished", UsageHistoryMessages.DeletionUnfinished);
        Add(inputs.HistoryWithdrawn && !inputs.HistoryHeld && inputs.HeldUnknown, "deletion-unknown", UsageHistoryMessages.DeletionUnknown);

        // Rows are held (the history text has the stored-data form) and no give is on record.
        Add(
            !kept && inputs.UsageHistory.Form == ConsentTextForm.StoredData && !inputs.HistoryGiveRecorded,
            "stored-without-record",
            UsageHistoryMessages.StoredWithoutRecord);

        // Stored data that the record says nothing about (#711). It follows what is held and answered, not the state name, so it
        // stays after the unreadable file is put aside and after a restart. A recorded withdrawal has its own messages.
        var historyLost = !kept && inputs.UsageHistory.Form == ConsentTextForm.StoredData && !inputs.HistoryGiveRecorded && !inputs.HistoryWithdrawn;
        Add(historyLost, "record-lost", UsageHistoryMessages.RecordLost);

        // The history is chosen about first: its removal takes the names with it, and a give of names needs it.
        Add(
            !kept && !historyLost && !inputs.HeldUnknown && inputs.AgentNames.Form == ConsentTextForm.StoredData && !inputs.NamesAnswered && !inputs.HistoryWithdrawn,
            "names-record-lost",
            UsageHistoryMessages.NamesRecordLost);

        // A new text that is not accepted takes nothing back (#883, ADR-0021, amendment of #654, decision 5).
        Add(IsNewText(inputs.UsageHistory.State), "history-earlier-permission", UsageHistoryMessages.HistoryEarlierPermission);
        Add(IsNewText(inputs.AgentNames.State), "names-earlier-permission", UsageHistoryMessages.NamesEarlierPermission);
        return notices;
    }

    private static bool IsNewText(ConsentState state) => state is ConsentState.NewTextPending or ConsentState.NewTextDeclined;
}
