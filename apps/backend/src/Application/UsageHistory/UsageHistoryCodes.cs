namespace SessionInsights.Application.UsageHistory;

/// <summary>
/// The fixed strings of the usage history endpoints (#554, D13): the codes of the 409 answers, which also serve as the reason of an
/// unavailable action, and the result of a Clear that had nothing to do. Kebab-case, never a path or a file name.
/// </summary>
public static class UsageHistoryCodes
{
    public const string ClearNotFinished = "clear-not-finished";
    public const string WithdrawalNotFinished = "withdrawal-not-finished";
    public const string ClearFailed = "clear-failed";
    public const string ExportFailed = "export-failed";
    public const string HistoryNotRecording = "history-not-recording";
    public const string ProjectKeyPresent = "project-key-present";
    public const string ProjectKeyUnreadable = "project-key-unreadable";
    public const string ClearTimeUnreadable = "clear-time-unreadable";
    public const string FolderNotRestricted = "folder-not-restricted";
    public const string ProjectKeyFailed = "project-key-failed";

    /// <summary>The reason of an unavailable Clear, and the result value of a DELETE that found nothing to clear.</summary>
    public const string NothingToClear = "nothing-to-clear";

    // The refusals of a consent answer (#555). "withdrawal-not-finished" and "folder-not-restricted" above serve it too.
    public const string TextOutdated = "text-outdated";
    public const string AlreadyGiven = "already-given";
    public const string ConsentRequired = "consent-required";
    public const string FolderConfirmationRequired = "folder-confirmation-required";
    public const string FolderNotConfirmable = "folder-not-confirmable";
    public const string AnswerNotSaved = "answer-not-saved";
    public const string NamesWithdrawalNotFinished = "names-withdrawal-not-finished";
}
