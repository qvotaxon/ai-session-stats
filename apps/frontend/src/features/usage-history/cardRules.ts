import { formatInteger, formatSize } from "@/lib/format";
import type { UsageHistory, UsageHistoryConsent } from "./api";

type State = UsageHistoryConsent["usageHistory"]["state"];

/** The state of a kind of consent in words, on its row of the Settings card. */
export const STATE_WORDS: Record<State, string> = {
  given: "On: you gave permission.",
  "not-asked": "Off: you have not answered yet.",
  declined: "Off: you chose not to keep this.",
  withdrawn: "Off: you withdrew your permission.",
  "new-text-pending": "Off: the text has changed and waits for your answer.",
  "new-text-declined": "Off: you did not accept the changed text.",
  "record-missing": "Off: the record of your permission cannot be found.",
  "record-unreadable": "Off: the record of your permission cannot be read.",
};

const counted = (count: number, one: string): string => `${formatInteger(count)} ${one}${count === 1 ? "" : "s"}`;

/** Whether anything of the usage history is stored, or may be: what is not known counts as held. */
const holdsSomething = (usage: UsageHistory | undefined): boolean => {
  const summary = usage?.summary;
  if (!summary) return true;
  return (
    (summary.rows ?? 0) > 0 ||
    (summary.nameRows ?? 0) > 0 ||
    summary.namesHeld ||
    summary.bytes > 0 ||
    (usage.asideConsentFiles?.length ?? 0) > 0
  );
};

/**
 * Whether the card offers "Withdraw and delete" besides the switch, which is off in every state but `given` and so
 * cannot withdraw there (ADR-0021, amendment of #543).
 */
export const offersWithdraw = (state: State, usage: UsageHistory | undefined): boolean => {
  if (state === "given" || state === "withdrawn") return false;
  return state === "new-text-pending" || state === "new-text-declined" || holdsSomething(usage);
};

type FolderFlag = Exclude<keyof UsageHistory["folderFlags"], "needsOwnSessionsConfirmation">;

/** What the card says about where the data and the session folders are (ADR-0021, decision 9 and finding F3). */
const FOLDER_NOTICES: Record<FolderFlag, string> = {
  dataRootConfigured: "The data folder is a folder you configured, not the default one.",
  dataRootSynchronised:
    "The data folder looks synchronised. If a sync client manages it, that client copies the files in it to its cloud.",
  dataRootNetwork:
    "The data folder is a network location, so its files are written to the computer or device that holds it.",
  sourceOrConfigFolderConfigured:
    "A session or configuration folder that Session Insights reads is set to another place than the default one.",
  processUserDiffersFromSourceOwner:
    "Session Insights runs under another Windows account than the one that owns a session folder it reads.",
};

export const folderNotices = (usage: UsageHistory | undefined): string[] =>
  Object.entries(FOLDER_NOTICES)
    .filter(([flag]) => usage?.folderFlags[flag as FolderFlag])
    .map(([, text]) => text);

/** The figures of the stored history for a confirmation; empty when they are not known. */
const storedFigures = (usage: UsageHistory | undefined): string => {
  const summary = usage?.summary;
  return summary && summary.months !== null && summary.rows !== null
    ? `: ${counted(summary.months, "month")}, ${counted(summary.rows, "row")}, ${formatSize(summary.bytes)}`
    : "";
};

/** `withNames`: the permission for names is given or names are still stored, and both go with the history. */
export const historyConfirmation = (usage: UsageHistory | undefined, withNames: boolean): string =>
  withNames
    ? `This withdraws your permission, also for names, and deletes all stored usage history${storedFigures(usage)} and the stored names. It cannot be undone.`
    : `This withdraws your permission and deletes all stored usage history${storedFigures(usage)}. It cannot be undone.`;

export const clearConfirmation = (usage: UsageHistory | undefined): string =>
  `This deletes all stored usage history${storedFigures(usage)}. Older sessions will not be added later. It cannot be undone.`;

/** `heldSessions` of the writer: nothing is said for 0 or when it is not there. */
export const heldSessionsText = (count: number | undefined): string => {
  if (!count) return "";
  return count === 1
    ? "1 session is no longer updated, so that none of its usage is counted twice. Its figures up to its last update are kept."
    : `${formatInteger(count)} sessions are no longer updated, so that none of their usage is counted twice. Their figures up to their last update are kept.`;
};

export const UNREADABLE_STORE_TEXT =
  "Usage history cannot be updated because one of its files cannot be read. Nothing was deleted.";

/** A consent record that was put aside (ADR-0021). In `withdrawn` there is nothing left to withdraw: Clear finishes it. */
export const asideText = (withdrawn: boolean): string =>
  `A copy of a consent file that was put aside is in the data folder. ${withdrawn ? "Clear deletes it." : "Withdrawing usage history deletes it."}`;

const storedNames = (usage: UsageHistory | undefined): string => {
  const rows = usage?.summary?.nameRows;
  return rows === null || rows === undefined ? "all stored names" : counted(rows, "stored name row");
};

export const namesConfirmation = (usage: UsageHistory | undefined): string =>
  `This withdraws your permission for names and deletes ${storedNames(usage)}. It cannot be undone.`;

export const heldNamesText = (usage: UsageHistory | undefined): string => {
  const rows = usage?.summary?.nameRows;
  if (rows === null || rows === undefined) return "Stored names are held.";
  return `${counted(rows, "stored name row")} ${rows === 1 ? "is" : "are"} held.`;
};
