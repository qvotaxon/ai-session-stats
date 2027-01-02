import { describe, expect, it } from "vitest";
import { ApiError } from "@/infrastructure/api";
import { usageHistoryCodeText, usageHistoryErrorText } from "./codeTexts";

/** "Codes of this resource" in docs/api-contract.md. */
const CODES = [
  "clear-not-finished",
  "withdrawal-not-finished",
  "clear-failed",
  "export-failed",
  "history-not-recording",
  "project-key-present",
  "project-key-unreadable",
  "clear-time-unreadable",
  "folder-not-restricted",
  "project-key-failed",
  "nothing-to-clear",
  "text-outdated",
  "already-given",
  "consent-required",
  "folder-confirmation-required",
  "folder-not-confirmable",
  "answer-not-saved",
  "names-withdrawal-not-finished",
  "withdrawal-not-saved",
  "names-withdrawal-not-saved",
  "withdrawal-not-saved-record-cannot-open",
  "names-withdrawal-not-saved-record-cannot-open",
  "withdrawal-not-saved-record-newer",
  "names-withdrawal-not-saved-record-newer",
  "record-cannot-open",
  "record-newer",
];

const FALLBACK = "Session Insights reported an error.";

const refusal = (code: string | null, status = 409) => new ApiError("Developer text.", status, "Conflict", null, code);

describe("usageHistoryCodeText", () => {
  it.each(CODES)("%s_HasItsOwnText", (code) => {
    expect(usageHistoryCodeText(code)).not.toBe(FALLBACK);
    expect(usageHistoryCodeText(code)).toMatch(/^[A-Z].*\.$/);
  });

  it("names-withdrawal-not-finished_NamesTheNextStart", () => {
    expect(usageHistoryCodeText("names-withdrawal-not-finished")).toBe(
      "Your permission for names is withdrawn, but not every stored name is deleted. Delete the names again. Session Insights also tries again at its next start.",
    );
  });

  it.each(["withdrawal-not-saved-record-newer", "names-withdrawal-not-saved-record-newer"])(
    "%s_SaysTheEarlierPermissionCountsAgain",
    (code) => {
      expect(usageHistoryCodeText(code)).toMatch(
        /After the update your earlier permission counts again, and storing goes on until you withdraw again\.$/,
      );
    },
  );

  it.each(["something-new", "toString", null])("%s_HasTheFallback", (code) => {
    expect(usageHistoryCodeText(code)).toBe(FALLBACK);
  });
});

describe("usageHistoryErrorText", () => {
  it("knownCode_UsesItsTextNotTheDeveloperText", () => {
    expect(usageHistoryErrorText(refusal("answer-not-saved"))).toBe(usageHistoryCodeText("answer-not-saved"));
  });

  it("badRequestWithoutACode_HasTheFallback", () => {
    expect(usageHistoryErrorText(refusal(null, 400))).toBe(FALLBACK);
  });

  it.each([
    new ApiError("Cannot reach the Session Insights service", null, "t", null, null, true),
    new ApiError("Open Session Insights from the Start Menu or the tray icon.", 401, "t", null),
  ])("noAnswerOrNoToken_KeepsTheClientsMessage", (error) => {
    expect(usageHistoryErrorText(error)).toBe(error.message);
  });
});
