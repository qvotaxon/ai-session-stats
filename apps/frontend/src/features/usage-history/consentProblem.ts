import { toApiError } from "@/infrastructure/api";
import type { ConsentAnswer, UsageHistoryConsent } from "./api";
import { usageHistoryErrorText } from "./codeTexts";

export type ConsentTextAction = "give" | "decline";

/** Why the last answer was not saved, as the dialog has to show it. */
export type ConsentProblem =
  /** A failed save: the same answer can be tried again, and closing leaves without an answer. */
  | { kind: "failed"; action: ConsentAnswer["action"]; message: string }
  /** Something changed: the same question is asked again with what is true now. */
  | { kind: "ask-again"; message: string }
  /** The question cannot be answered now: all that is left is to close. */
  | { kind: "stop"; messages: string[] };

/** The notices that say why a session folder cannot be confirmed. */
const CANNOT_CHECK_NOTICES = new Set(["cannot-switch-on", "cannot-check"]);

/** The labels of the API with the names the consent texts use. */
export const CLI_NAMES: Record<string, string> = { claude: "Claude Code", copilot: "Copilot CLI" };

/** The reasons of a folder that cannot be confirmed: they belong to the "cannot check" message, never to the box. */
export const CANNOT_CHECK_KINDS = new Set(["not-local", "not-fully-qualified"]);

type Notices = UsageHistoryConsent["ownSessions"]["notices"];

/** The words of the notices, with the reason of each folder that cannot be checked under the message that says so. */
export const noticeLines = (view: UsageHistoryConsent, notices: Notices): string[] =>
  notices.flatMap((notice) =>
    notice.id === "cannot-check"
      ? [
          notice.text,
          ...view.ownSessions.raised
            .filter((folder) => CANNOT_CHECK_KINDS.has(folder.kind))
            .map((folder) => `${CLI_NAMES[folder.source] ?? folder.source}: ${folder.reason}`),
        ]
      : [notice.text],
  );

export const cannotCheckReasons = (view: UsageHistoryConsent): string[] =>
  noticeLines(
    view,
    view.ownSessions.notices.filter((notice) => CANNOT_CHECK_NOTICES.has(notice.id)),
  );

export interface Refusal {
  problem: ConsentProblem;
  /** The question is asked again, so nothing stays ticked for a text that was not read. */
  askedAgain: boolean;
}

/**
 * What a refused or failed give or decline leaves on screen. A refusal is shown with a new reading of the view, which
 * `refetch` gets.
 */
export const readRefusal = async (
  action: ConsentTextAction,
  error: unknown,
  refetch: () => Promise<{ data?: UsageHistoryConsent; isError: boolean }>,
): Promise<Refusal> => {
  const failure = toApiError(error);
  const message = usageHistoryErrorText(failure);
  const failed: ConsentProblem = { kind: "failed", action, message };
  const refusal = (problem: ConsentProblem, askedAgain = false): Refusal => ({ problem, askedAgain });

  switch (failure.code) {
    case "text-outdated":
    case "folder-confirmation-required": {
      // Without a new reading there is nothing new to ask about.
      const read = await refetch();
      return refusal(read.isError ? failed : { kind: "ask-again", message }, true);
    }
    case "folder-not-confirmable": {
      const read = await refetch();
      const reasons = read.data ? cannotCheckReasons(read.data) : [];
      return refusal({ kind: "stop", messages: reasons.length > 0 ? reasons : [message] });
    }
    // Said on screen, not closed: the user may just have answered no (#555).
    case "already-given":
    case "consent-required":
      await refetch();
      return refusal({ kind: "stop", messages: [message] });
    default:
      return refusal(failed);
  }
};
