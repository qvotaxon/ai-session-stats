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

/** What no removal reaches: said when switching off, at a names removal and at a lost-record removal, not at a Clear. */
export const COPIES_STAY = "It does not delete copies you saved or backups.";

/** `withNames`: the permission for names is given or names are still stored, and both go with the history. */
export const historyConfirmation = (usage: UsageHistory | undefined, withNames: boolean): string =>
  withNames
    ? `This withdraws your permission, also for names, and deletes all stored usage history${storedFigures(usage)} and the stored names. It cannot be undone.`
    : `This withdraws your permission and deletes all stored usage history${storedFigures(usage)}. It cannot be undone.`;

export const clearConfirmation = (usage: UsageHistory | undefined): string =>
  `This deletes all stored usage history${storedFigures(usage)} and the stored names. Older sessions are not added again unless you switch usage history off and on. It cannot be undone.`;

/** `heldSessions` of the writer: nothing is said for 0 or when it is not there. */
export const heldSessionsText = (count: number | undefined): string => {
  if (!count) return "";
  return count === 1
    ? "1 session is no longer updated, so that none of its usage is counted twice. Its figures up to its last update are kept."
    : `${formatInteger(count)} sessions are no longer updated, so that none of their usage is counted twice. Their figures up to their last update are kept.`;
};

export const UNREADABLE_STORE_TEXT =
  "Usage history cannot be updated because one of its files cannot be read. Nothing was deleted.";

/**
 * The line about a file that cannot be read, or nothing. The list of the app's own sessions is named only when it is the one
 * file that cannot be read (#743). Nothing with an unfinished Clear, where "Nothing was deleted" can be untrue.
 */
export const unreadableText = (usage: UsageHistory | undefined): string => {
  if (!usage || usage.clearPending) return "";
  if (usage.storeUnreadable) return UNREADABLE_STORE_TEXT;
  return usage.excludedSessionsUnreadable
    ? `${UNREADABLE_STORE_TEXT} Repair or remove the file excluded-sessions.json.`
    : "";
};

/** A consent record that was put aside (ADR-0021). In `withdrawn` there is nothing left to withdraw: Clear finishes it. */
export const asideText = (withdrawn: boolean): string =>
  `A copy of a consent file that was put aside is in the data folder. ${withdrawn ? "Clear deletes it." : "Withdrawing usage history deletes it."}`;

const storedNames = (usage: UsageHistory | undefined): string => {
  const rows = usage?.summary?.nameRows;
  return rows === null || rows === undefined ? "all stored names" : counted(rows, "stored name row");
};

export const namesConfirmation = (usage: UsageHistory | undefined): string =>
  `This withdraws your permission for names and deletes ${storedNames(usage)}. It cannot be undone.`;

/**
 * After a withdrawal that did not finish the next start deletes the names without another action; after one of the usage
 * history, Clear does it now.
 */
export const heldNamesText = (
  usage: UsageHistory | undefined,
  historyWithdrawn: boolean,
  namesWithdrawn: boolean,
): string => {
  const rows = usage?.summary?.nameRows;
  const unknown = rows === null || rows === undefined;
  const held = unknown
    ? "Stored names are held."
    : `${counted(rows, "stored name row")} ${rows === 1 ? "is" : "are"} held.`;
  const one = rows === 1;
  if (historyWithdrawn) return `${held} Choose Clear to delete ${one ? "it" : "them"}.`;
  const stay = namesWithdrawn
    ? `Session Insights tries to delete ${one ? "it" : "them"} again at its next start.`
    : `${one ? "It is" : "They are"} kept until you delete ${one ? "it" : "them"}.`;
  return `${held} ${stay}`;
};

/** The server notice that the earlier permission of a kind still applies, sent only while its new text is not accepted. */
const EARLIER_PERMISSION = {
  "usage-history": "history-earlier-permission",
  "agent-names": "names-earlier-permission",
} as const;

export const EARLIER_PERMISSION_IDS: readonly string[] = Object.values(EARLIER_PERMISSION);

export const earlierPermissionText = (
  view: UsageHistoryConsent | undefined,
  kind: keyof typeof EARLIER_PERMISSION,
): string | undefined => view?.ownSessions.notices.find((notice) => notice.id === EARLIER_PERMISSION[kind])?.text;

/** The notices for stored data that the consent record says nothing about (#711), by their server id. */
const LOST_RECORD = [
  {
    id: "record-lost",
    kind: "usage-history",
    title: "There is no record of your permission for the stored usage history",
  },
  { id: "names-record-lost", kind: "agent-names", title: "There is no record of your permission for stored names" },
] as const;

/** The notice for stored data without a record, if the view has one. The text is the server's. */
export const lostRecordNotice = (view: UsageHistoryConsent | undefined) => {
  for (const { id, kind, title } of LOST_RECORD) {
    const text = view?.ownSessions.notices.find((notice) => notice.id === id)?.text;
    if (text) return { kind, title, text };
  }
  return undefined;
};

/** The notices for a consent record that is kept but cannot be used now: nothing is to be removed or answered. */
const KEPT_RECORD = [
  { id: "record-cannot-open", title: "Your saved answers cannot be opened" },
  { id: "record-newer", title: "Your saved answers are from a newer version" },
] as const;

export const keptRecordNotice = (view: UsageHistoryConsent | undefined) => {
  for (const { id, title } of KEPT_RECORD) {
    const text = view?.ownSessions.notices.find((notice) => notice.id === id)?.text;
    if (text) return { title, text };
  }
  return undefined;
};

const NOT_REACHED = `${COPIES_STAY} It cannot be undone.`;

/**
 * The consent files that removing the usage history deletes besides the data: an unreadable one that is still in place
 * (it is put aside first) and those that were put aside before. When the latter are not known, the words are
 * conditional.
 */
const deletedConsentFiles = (usage: UsageHistory | undefined, state: State): string => {
  const unreadable = state === "record-unreadable" ? "the consent file that cannot be read" : null;
  const asides = usage?.asideConsentFiles?.length;
  const aside =
    asides === undefined
      ? "any consent file that was put aside"
      : asides === 0
        ? null
        : asides === 1
          ? "the consent file that was put aside"
          : "the consent files that were put aside";
  if (!unreadable && !aside) return "";

  const both = unreadable !== null && aside !== null;
  const list = both ? `, ${unreadable} and ${aside}` : ` and ${unreadable ?? aside}`;
  const after =
    both || (asides ?? 0) > 1
      ? "so they cannot be restored after this"
      : asides === undefined && !unreadable
        ? "so such a file cannot be restored after this"
        : "so that file cannot be restored after this";
  return `${list}, ${after}`;
};

/** Removing from that notice. A part that is not known is left out, never guessed. */
export const lostRemovalConfirmation = (
  kind: "usage-history" | "agent-names",
  usage: UsageHistory | undefined,
  state: State,
): string => {
  const summary = usage?.summary;
  const nameRows = summary?.nameRows ?? null;
  const names = nameRows === null ? null : counted(nameRows, "name row");
  if (kind === "agent-names") {
    return `This deletes all stored names${names ? `: ${names}` : ""}. ${NOT_REACHED}`;
  }
  const figures =
    summary && summary.months !== null && summary.rows !== null
      ? [counted(summary.months, "month"), counted(summary.rows, "row"), names, formatSize(summary.bytes)]
          .filter(Boolean)
          .join(", ")
      : "";
  return `This deletes all stored usage history and names${figures ? `: ${figures}` : ""}. It also deletes the project key${deletedConsentFiles(usage, state)}. ${NOT_REACHED}`;
};

/** How the user puts the consent file back by hand. The newest copy only: an older one can bring back an old permission. */
export const restoreSteps = (usage: UsageHistory | undefined, state: State): string => {
  const folder = usage ? `the folder ${usage.dataFolder}` : "the data folder";
  // The names sort by their time stamp.
  const newest = usage?.asideConsentFiles
    ?.map((file) => file.name)
    .sort()
    .at(-1);
  const put = newest
    ? `rename ${newest} to consents.json, or put back your own backup under that name`
    : "put back your own backup of consents.json";
  // In `record-unreadable` the file is still in place, and may only be held, closed to this account or newer.
  const step =
    state === "record-unreadable"
      ? `Close Session Insights. In ${folder}, consents.json is still there. It may be a good file: another program can ` +
        "hold it open, your account may not be allowed to read it, or a newer version of Session Insights may have " +
        "written it. If so, solve that and start Session Insights again. If you replace the file instead, move it to " +
        `another folder first, so that you keep it. Then ${put} and start Session Insights again. `
      : `Close Session Insights. In ${folder}, ${put}. Then start Session Insights again. `;
  // In the other states a consents.json that can be read is there now.
  const overwrites =
    state === "record-missing" || state === "record-unreadable"
      ? ""
      : " A consents.json file is there now with your later answers. Replacing it loses them.";
  return (
    `${step}If the file still cannot be read, this message comes back and nothing is deleted. ` +
    `If the restored file records that you withdrew your permission, Session Insights then deletes that data.${overwrites}`
  );
};
