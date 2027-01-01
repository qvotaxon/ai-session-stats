namespace SessionInsights.Application.Snapshots;

/// <summary>
/// Status messages about storing usage history (issue #634), which the consent screens show. They are not consent texts: no answer is
/// recorded for them, so they have no version and a change asks nobody again. Each has a pin, so that a review sees a change.
/// </summary>
public static class UsageHistoryMessages
{
    /// <summary>A flag is raised, a folder cannot be confirmed and the state is not given.</summary>
    public const string CannotSwitchOn = "Usage history cannot be switched on now.";

    /// <summary>A flag is raised and a folder cannot be confirmed, in any state. No confirmation box is shown.</summary>
    public const string CannotCheck =
        "Session Insights could not check a session folder that it reads, so you cannot confirm that it holds only your own sessions. "
        + "It can check a folder that exists, is on a built-in (fixed) drive, not a removable or network one, can be opened, and is given as a full path that starts with a drive letter, such as C:\\. "
        + "CLAUDE_CONFIG_DIR, COPILOT_HOME and the configuration of Session Insights decide which folders it reads; without those, it reads the standard folders in your user folder. "
        + "After a change, start Session Insights again. "
        + "If your folders are already like that, changing them does not help: Session Insights then could not find your Windows user folder or could not finish the check.";

    /// <summary>The state is given, a flag is raised and the latest confirmation does not cover it.</summary>
    public const string Paused =
        "Storing usage history is paused, because Session Insights cannot tell that every session folder it reads is yours. "
        + "No new figures or names are stored. The pause deletes nothing: what is stored stays, also sessions that Session Insights started itself and otherwise removes. "
        + "You can still use Clear or switch usage history off.";

    /// <summary>With <see cref="Paused"/>, when the raised folders can be confirmed.</summary>
    public const string Resume =
        "To store again, read the text about usage history again and confirm your session folders. "
        + "Sessions from the pause are then added as far as Claude Code and Copilot CLI still keep them, apart from usage from before a Clear.";

    /// <summary>Beside "Start a new project key", while paused.</summary>
    public const string NotWhilePaused = "This does not work while storing usage history is paused.";

    /// <summary>Usage history is held and no give is on record; on screen only while a withdrawal did not finish.</summary>
    public const string StoredWithoutRecord =
        "Usage history is stored, but there is no record of your permission. No new usage history is stored. You can delete it with Clear.";

    /// <summary>Usage history is held and the record says nothing about it: lost, unreadable, put aside or without an answer (issue #711).</summary>
    public const string RecordLost =
        "Session Insights still has stored usage history, but it has no record of your permission for it. "
        + "The file with your answers is missing, cannot be read or holds no permission for it. "
        + "No new usage history is stored and what is stored is kept until you choose.";

    /// <summary>Names are held and the record says nothing about them (issue #711).</summary>
    public const string NamesRecordLost =
        "Names of subagents, skills and plugins are still stored. "
        + "The file with your answers is missing, cannot be read or holds no permission for them. "
        + "No new names are stored and the stored ones are kept until you choose.";

    /// <summary>The text about usage history got a new version, and it is not answered or was declined (issue #883).</summary>
    public const string HistoryEarlierPermission =
        "Your earlier permission still applies to the usage history that is already stored: it stays, and the Trends page still shows it. "
        + "No new usage history is stored until you accept the changed text. "
        + "To take that permission back and delete what is stored, choose \"Withdraw and delete\" in Settings, under Usage history.";

    /// <summary>The same as <see cref="HistoryEarlierPermission"/>, for the text about names.</summary>
    public const string NamesEarlierPermission =
        "Your earlier permission still applies to the names that are already stored: they stay, and the Trends page still shows them. "
        + "No new names are stored until you accept the changed text. "
        + "To take that permission back and delete the names, choose \"Delete names\" in Settings, under Usage history.";

    /// <summary>The record is locked or closed to this account (issue #924).</summary>
    public const string RecordCannotOpen =
        "consents.json, the file with your answers, cannot be opened. "
        + "Your earlier answers are kept and count again once the file can be read. "
        + "Close the program that uses it, or check that your account is allowed to read it. "
        + "Nothing new is stored until then. "
        + "Clear deletes the stored usage history and names. Clear does not withdraw your permission.";

    /// <summary>The record is from a newer version (issue #924).</summary>
    public const string RecordNewer =
        "Your answers were saved by a newer version of Session Insights. "
        + "They are kept and count again once you update Session Insights. "
        + "Nothing new is stored until then. "
        + "Clear deletes the stored usage history and names. Clear does not withdraw your permission.";

    /// <summary>Usage history is given and the start-up work is not done yet.</summary>
    public const string RestartNeeded = "Recording starts again after you restart Session Insights.";

    public const string AnswerNotSavedCannotOpen =
        "Your answer was not saved, because consents.json cannot be opened. "
        + "Close the program that uses it, or check that your account is allowed to read it, and try again.";

    public const string AnswerNotSavedNewer =
        "Your answers were saved by a newer version of Session Insights. Update Session Insights to use them. "
        + "Nothing was changed or deleted, and nothing new is stored.";

    public const string WithdrawalNotSaved =
        "Your withdrawal is not saved, because a file could not be read or written. "
        + "Session Insights stores no new usage history until it restarts, and nothing was deleted. Withdraw again to save it.";

    public const string NamesWithdrawalNotSaved =
        "Your withdrawal for names is not saved, because a file could not be read or written. "
        + "Session Insights stores no new names until it restarts, and nothing was deleted. Switch names off again to save it.";

    private const string ClearDeletesNow = " To delete what is stored now, choose Clear. That deletes the usage history and the names.";

    public const string WithdrawalNotSavedCannotOpen = WithdrawalNotSaved + ClearDeletesNow;

    public const string NamesWithdrawalNotSavedCannotOpen = NamesWithdrawalNotSaved + ClearDeletesNow;

    private const string PermissionCountsAgain =
        " After the update your earlier permission counts again, and storing goes on until you withdraw again.";

    public const string WithdrawalNotSavedNewer =
        "Your withdrawal is not saved, because your answers were saved by a newer version of Session Insights. "
        + "This version stores nothing new. Update Session Insights, then withdraw again." + ClearDeletesNow
        + PermissionCountsAgain;

    public const string NamesWithdrawalNotSavedNewer =
        "Your withdrawal for names is not saved, because your answers were saved by a newer version of Session Insights. "
        + "This version stores nothing new. Update Session Insights, then switch names off again." + ClearDeletesNow
        + PermissionCountsAgain;

    /// <summary>The usage history is withdrawn and something of it is still held.</summary>
    public const string DeletionUnfinished =
        "Not everything is deleted yet. Choose Clear to try again. Session Insights also tries again at its next start.";

    /// <summary>The usage history is withdrawn and the files cannot be listed.</summary>
    public const string DeletionUnknown = "Session Insights cannot check whether everything is deleted. Choose Clear to try again.";
}
