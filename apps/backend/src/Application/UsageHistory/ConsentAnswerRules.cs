using System;
using System.Linq;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Application.UsageHistory;

/// <summary>A consent answer after strict parsing. <see cref="Shown"/> is null for a withdrawal, which shows no text.</summary>
public sealed record ParsedConsentAnswer(string Kind, ConsentAction Action, ConsentSurface Surface, ConsentShown? Shown);

/// <summary>The rules of the answer to a consent question (#555). Pure: facts in, a parsed answer or a refusal out.</summary>
public static class ConsentAnswerRules
{
    /// <summary>
    /// Strict: an unknown or missing label is a <see cref="RequestValidationException"/>. A withdrawal reads the kind, the action and the
    /// surface only, so that nothing about a text can stand in the way of withdrawing.
    /// </summary>
    public static ParsedConsentAnswer Parse(AnswerConsentCommand command, ConsentCatalogue catalogue)
    {
        var kind = command.Kind is ConsentKinds.UsageHistory or ConsentKinds.AgentNames
            ? command.Kind
            : throw Invalid("kind");
        var action = command.Action switch
        {
            "give" => ConsentAction.Give,
            "decline" => ConsentAction.Decline,
            "withdraw" => ConsentAction.Withdraw,
            _ => throw Invalid("action"),
        };
        var surface = ConsentLabels.TryParse(command.Surface, out ConsentSurface parsedSurface) ? parsedSurface : throw Invalid("surface");
        if (action == ConsentAction.Withdraw)
        {
            return new ParsedConsentAnswer(kind, action, surface, null);
        }

        var version = command.TextVersion ?? throw Invalid("textVersion");

        // For a version that is not the current one this only bounds the revision; the version itself is refused afterwards, as outdated.
        var revision = command.TextRevision is { } given && given >= 1 && given <= catalogue.LatestRevision(kind, version)
            ? given
            : throw Invalid("textRevision");
        var variant = ConsentLabels.TryParse(command.TextVariant, out ConsentTextVariant parsedVariant) ? parsedVariant : throw Invalid("textVariant");
        var form = ConsentLabels.TryParse(command.TextForm, out ConsentTextForm parsedForm) ? parsedForm : throw Invalid("textForm");
        var confirmation = command.OwnSessions is { } choices ? new OwnSessionsConfirmation([.. choices.Select(Confirmed)]) : null;

        return new ParsedConsentAnswer(kind, action, surface, new ConsentShown(version, revision, variant, form, surface, confirmation));
    }

    /// <summary>
    /// The refusals that need no write, in order: a text that is no longer current, a give of a text for another folder than today's, and a
    /// decline that would arrive after a give (a second tab) and so stop the storing without the user asking. A changed form is not
    /// refused: rows can arrive while the text is open, and the record names the form that was shown.
    /// </summary>
    public static void EnsureAllowed(ParsedConsentAnswer answer, ConsentCatalogue catalogue, ConsentTextVariant variantNow, ConsentState state)
    {
        if (answer.Shown is not { } shown)
        {
            return;
        }

        if (shown.Version != catalogue.CurrentVersion(answer.Kind) || (answer.Action == ConsentAction.Give && shown.Variant != variantNow))
        {
            throw new ConflictException("The text changed after it was shown. Read it again and answer again.", UsageHistoryCodes.TextOutdated);
        }

        if (answer.Action == ConsentAction.Decline && state == ConsentState.Given)
        {
            throw new ConflictException("This was already switched on, so nothing was changed. Switch it off in Settings.", UsageHistoryCodes.AlreadyGiven);
        }
    }

    /// <summary>Turns a refusal of the consent layer into its answer.</summary>
    public static void EnsureDone(ConsentChangeResult result)
    {
        switch (result)
        {
            case ConsentChangeResult.Done:
                return;
            case ConsentChangeResult.UnknownKind:
                throw Invalid("kind");
            case ConsentChangeResult.NamesNeedHistory:
                throw new ConflictException("Agent names need usage history to be on.", UsageHistoryCodes.ConsentRequired);
            case ConsentChangeResult.FolderNotRestricted:
                throw new ConflictException("The usage history folder could not be limited to your user account.", UsageHistoryCodes.FolderNotRestricted);
            case ConsentChangeResult.FileNotRestricted:
                throw NotSaved();
            case ConsentChangeResult.FolderConfirmationRequired:
                throw new ConflictException("A session folder needs your confirmation first.", UsageHistoryCodes.FolderConfirmationRequired);
            case ConsentChangeResult.FolderNotConfirmable:
                throw new ConflictException("A session folder cannot be checked, so usage history cannot be switched on.", UsageHistoryCodes.FolderNotConfirmable);
            default:
                throw new ArgumentOutOfRangeException(nameof(result));
        }
    }

    /// <summary>The refusal of a give or a decline that was not saved, saying so when the record itself is the reason (#924).</summary>
    public static ConflictException NotSaved(ConsentRecordProblem problem) => problem switch
    {
        ConsentRecordProblem.CannotOpen =>
            new ConflictException(UsageHistoryMessages.AnswerNotSavedCannotOpen, UsageHistoryCodes.RecordCannotOpen),
        ConsentRecordProblem.Newer => new ConflictException(UsageHistoryMessages.AnswerNotSavedNewer, UsageHistoryCodes.RecordNewer),
        _ => NotSaved(),
    };

    /// <summary>The refusal of a withdrawal that was not saved (#924): storing of the kind is stopped for this run.</summary>
    public static ConflictException WithdrawalNotSaved(string kind, ConsentRecordProblem problem)
    {
        var names = kind == ConsentKinds.AgentNames;
        var (text, code) = problem switch
        {
            ConsentRecordProblem.CannotOpen => names
                ? (UsageHistoryMessages.NamesWithdrawalNotSavedCannotOpen, UsageHistoryCodes.NamesWithdrawalNotSavedCannotOpen)
                : (UsageHistoryMessages.WithdrawalNotSavedCannotOpen, UsageHistoryCodes.WithdrawalNotSavedCannotOpen),
            ConsentRecordProblem.Newer => names
                ? (UsageHistoryMessages.NamesWithdrawalNotSavedNewer, UsageHistoryCodes.NamesWithdrawalNotSavedNewer)
                : (UsageHistoryMessages.WithdrawalNotSavedNewer, UsageHistoryCodes.WithdrawalNotSavedNewer),
            _ => names
                ? (UsageHistoryMessages.NamesWithdrawalNotSaved, UsageHistoryCodes.NamesWithdrawalNotSaved)
                : (UsageHistoryMessages.WithdrawalNotSaved, UsageHistoryCodes.WithdrawalNotSaved),
        };
        return new ConflictException(text, code);
    }

    public static ConflictException NotSaved() =>
        new("Your answer could not be saved. Close other programs that may use the data folder and try again.", UsageHistoryCodes.AnswerNotSaved);

    /// <summary>A recorded withdrawal whose deletes failed: history is finished by a Clear or the next start, names by withdrawing again.</summary>
    public static ConflictException NotFinished(string kind) =>
        kind == ConsentKinds.UsageHistory
            ? new ConflictException(ClearAnswer.WithdrawalNotFinishedDetail, UsageHistoryCodes.WithdrawalNotFinished)
            : new ConflictException("The withdrawal is recorded, but not every name is deleted. Withdraw again to finish deleting them. The app also tries again at its next start.",UsageHistoryCodes.NamesWithdrawalNotFinished);

    private static ConfirmedKind Confirmed(OwnSessionsChoiceDto? choice) =>
        OwnSessionsLabels.TryParse(choice?.Source, out OwnSessionsSource source) && OwnSessionsLabels.TryParse(choice?.Kind, out OwnFolderResult kind)
            ? new ConfirmedKind(source, kind)
            : throw Invalid("ownSessions");

    private static RequestValidationException Invalid(string field) => new($"{field} is missing or not a supported value.");
}
