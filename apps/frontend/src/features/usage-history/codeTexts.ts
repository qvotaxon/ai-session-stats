import type { ApiError } from "@/infrastructure/api";

/**
 * The words for the `code` values of `/api/v1/usage-history` (docs/api-contract.md). A code describes the setup, never
 * the person (ADR-0029).
 */
const TEXTS = {
  "clear-not-finished": "The Clear is not finished.",
  "withdrawal-not-finished":
    "Your permission is withdrawn, but deleting the stored history did not finish. The next start of Session Insights finishes it.",
  "clear-failed": "Nothing was cleared, because a file could not be changed.",
  "export-failed": "The copy was not made, because a file could not be read.",
  "history-not-recording": "Usage history is not being recorded, so no project key can be started.",
  "project-key-present": "There is already a project key.",
  "project-key-unreadable": "The project key cannot be read, so no new key is started.",
  "clear-time-unreadable": "The time of the last Clear cannot be read, so no new key is started.",
  "folder-not-restricted":
    "Nothing was written, because the usage history folder could not be limited to your account.",
  "project-key-failed": "No project key was started, because a file could not be written. Try again.",
  "nothing-to-clear": "There is nothing to clear.",
  "text-outdated": "Nothing was saved, because the text has changed. Read it again and answer again.",
  "already-given": "Nothing changed, because this is already switched on. You can switch it off in Settings.",
  "consent-required": "Names cannot be switched on while usage history is off. Switch usage history on first.",
  "folder-confirmation-required":
    "Nothing was saved. Confirm that the session folders Session Insights reads hold only your own sessions.",
  "folder-not-confirmable": "Nothing was saved, because a session folder cannot be checked.",
  "answer-not-saved": "Your answer was not saved, because a file could not be written. Try again.",
  "names-withdrawal-not-finished":
    "Your permission for names is withdrawn, but not every stored name is deleted. Delete the names again. Session Insights also tries again at its next start.",
};

const FALLBACK = "Session Insights reported an error.";

export const usageHistoryCodeText = (code: string | null): string =>
  code !== null && Object.hasOwn(TEXTS, code) ? TEXTS[code as keyof typeof TEXTS] : FALLBACK;

/**
 * The words for a failed call, never its developer text. Without an answer, or without a token, the client's own message
 * says what to do. A 400 of the framework has no `code` and gets the fallback.
 */
export const usageHistoryErrorText = (error: ApiError): string =>
  error.unreachable || error.status === 401 ? error.message : usageHistoryCodeText(error.code);

/**
 * The words for a copy that was not made. The answer to the export is a file, so a `code` in it is not read: its only
 * 409 is `export-failed`. `fileChosen`: the user chose a file, which can be left empty.
 */
export const usageHistoryExportErrorText = (error: ApiError, fileChosen: boolean): string => {
  const text =
    error.status === 409
      ? TEXTS["export-failed"]
      : error.unreachable || error.status === 401
        ? `The copy was not made. ${error.message}`
        : "The copy was not made.";
  return fileChosen ? `${text} The file you chose may be empty.` : text;
};
