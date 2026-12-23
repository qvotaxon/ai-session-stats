import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { renderWithQuery } from "@/common/testSetup/renderHelpers";
import { usageHistoryApi, type UsageHistoryConsent } from "../api";
import { makeConsentView, makeUsageHistory } from "../testData";
import { ConsentPrompt } from "./ConsentPrompt";

type KindView = UsageHistoryConsent["usageHistory"];

const HISTORY_TITLE = "Keep your usage history";
const NAMES_TITLE = "Keep the names of agents, skills and plugins";
const CONFIRMATION = "A made-up confirmation.";
const TICK_FIRST = "Tick this box to keep your usage history.";

const view = (
  history: Partial<KindView> = {},
  names: Partial<KindView> = {},
  ownSessions: Partial<UsageHistoryConsent["ownSessions"]> = {},
): UsageHistoryConsent => {
  const base = makeConsentView();
  return {
    usageHistory: { ...base.usageHistory, state: "not-asked", asks: true, ...history },
    agentNames: { ...base.agentNames, state: "not-asked", asks: false, ...names },
    ownSessions: { ...base.ownSessions, ...ownSessions },
  };
};

const raisedFolder: Partial<UsageHistoryConsent["ownSessions"]> = {
  flagRaised: true,
  confirmable: true,
  raised: [{ source: "claude", kind: "other-owner", reason: "Another owner." }],
  block: {
    heading: "A made-up question?",
    warning: "A made-up warning.",
    confirmation: CONFIRMATION,
    consequence: "A made-up consequence.",
    record: "A made-up record.",
  },
};

/** The view the server gives once the history question is answered with Keep. */
const afterKeep = (names: Partial<KindView> = {}) => view({ state: "given", asks: false }, names);

const consent = () => vi.spyOn(usageHistoryApi, "consent");
const answered = () => vi.spyOn(usageHistoryApi, "answerConsent").mockResolvedValue({ deleted: null });

const renderPrompt = () =>
  renderWithQuery(
    <>
      <main id="main-content" tabIndex={-1}>
        Page
      </main>
      <ConsentPrompt />
    </>,
  );

const dialog = (name: string) => screen.findByRole("dialog", { name });
const button = (name: string) => screen.getByRole("button", { name });
const gone = () => waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
const overlay = () => document.querySelector<HTMLElement>('[data-slot="dialog-overlay"]')!;

const shown = { surface: "prompt", textVersion: 1, textRevision: 1, textVariant: "default-folder", textForm: "normal" };

beforeEach(() => {
  vi.spyOn(usageHistoryApi, "clear").mockResolvedValue("done");
  vi.spyOn(usageHistoryApi, "get").mockResolvedValue(makeUsageHistory());
});
afterEach(() => vi.restoreAllMocks());

describe("ConsentPrompt, opening", () => {
  it("ConsentPrompt_NothingAsks_StaysClosed", async () => {
    const read = consent().mockResolvedValue(view({ asks: false }));
    renderPrompt();

    await waitFor(() => expect(read).toHaveBeenCalled());
    await expect(screen.findByRole("dialog", {}, { timeout: 100 })).rejects.toThrow();
  });

  it("ConsentPrompt_ReadFails_StaysClosed", async () => {
    const read = consent().mockRejectedValue(new Error("made up"));
    renderPrompt();

    await waitFor(() => expect(read).toHaveBeenCalled());
    await expect(screen.findByRole("dialog", {}, { timeout: 100 })).rejects.toThrow();
  });

  it("ConsentPrompt_HistoryAsks_ShowsTheServerTextWithFocusOnTheHeading", async () => {
    consent().mockResolvedValue(view());
    renderPrompt();

    const prompt = await dialog(HISTORY_TITLE);

    expect(within(prompt).getByText("An example paragraph.")).toBeInTheDocument();
    await waitFor(() => expect(within(prompt).getByRole("heading", { name: HISTORY_TITLE })).toHaveFocus());
  });

  it("ConsentPrompt_Buttons_HaveTheSameVariantAndSizeAndNothingIsSelected", async () => {
    consent().mockResolvedValue(view());
    renderPrompt();
    await dialog(HISTORY_TITLE);

    const keep = button("Keep");
    const refuse = button("Do not keep");

    expect(keep).toHaveAttribute("data-variant", "outline");
    expect(refuse).toHaveAttribute("data-variant", "outline");
    expect(keep.getAttribute("data-size")).toBe(refuse.getAttribute("data-size"));
    expect(keep).not.toHaveFocus();
    expect(refuse).not.toHaveFocus();
    expect(keep).not.toHaveAttribute("aria-pressed");
    expect(refuse).not.toHaveAttribute("aria-pressed");
  });

  it("ConsentPrompt_OnlyNamesAsk_OpensTheNamesQuestion", async () => {
    consent().mockResolvedValue(afterKeep({ asks: true }));
    renderPrompt();

    expect(await dialog(NAMES_TITLE)).toBeInTheDocument();
  });
});

describe("ConsentPrompt, answering", () => {
  it("ConsentPrompt_DoNotKeep_SendsOneDeclineWithTheShownTextAndNoGive", async () => {
    consent()
      .mockResolvedValueOnce(view())
      .mockResolvedValue(afterKeep({ asks: true }));
    const answer = answered();
    renderPrompt();
    await dialog(HISTORY_TITLE);

    await userEvent.click(button("Do not keep"));

    await gone();
    expect(answer).toHaveBeenCalledTimes(1);
    expect(answer).toHaveBeenCalledWith({ kind: "usage-history", action: "decline", ...shown });
    expect(screen.getByRole("main")).toHaveFocus();
  });

  it.each(["Escape", "the Close button"])(
    "ConsentPrompt_ClosedWith %s, SendsOneDeclineAndDoesNotReopen",
    async (way) => {
      const read = consent().mockResolvedValue(view());
      const answer = answered();
      renderPrompt();
      await dialog(HISTORY_TITLE);

      if (way === "Escape") await userEvent.keyboard("{Escape}");
      else await userEvent.click(button("Close"));

      await gone();
      // The answer of the mock still asks, as a stale read would.
      await waitFor(() => expect(read.mock.calls.length).toBeGreaterThan(1));
      await expect(screen.findByRole("dialog", {}, { timeout: 100 })).rejects.toThrow();
      expect(answer).toHaveBeenCalledTimes(1);
      expect(answer).toHaveBeenCalledWith({ kind: "usage-history", action: "decline", ...shown });
    },
  );

  it("ConsentPrompt_ClickBesideTheDialog_SendsNothingAndStaysOpen", async () => {
    consent().mockResolvedValue(view());
    const answer = answered();
    renderPrompt();
    await dialog(HISTORY_TITLE);

    await userEvent.click(overlay());

    await expect(waitFor(() => expect(screen.queryByRole("dialog")).toBeNull(), { timeout: 100 })).rejects.toThrow();
    expect(answer).not.toHaveBeenCalled();
  });

  it("ConsentPrompt_EscWhileAKeepIsBeingSent_SendsNothingMore", async () => {
    consent().mockResolvedValue(view());
    const answer = vi.spyOn(usageHistoryApi, "answerConsent").mockReturnValue(new Promise(() => {}));
    renderPrompt();
    await dialog(HISTORY_TITLE);

    await userEvent.click(button("Keep"));
    await userEvent.keyboard("{Escape}");
    await userEvent.click(button("Keep"));

    expect(button("Keep")).toHaveAttribute("aria-busy", "true");
    expect(button("Do not keep")).toBeDisabled();
    expect(button("Close")).toBeDisabled();
    expect(screen.getByRole("dialog")).toBeInTheDocument();
    expect(answer).toHaveBeenCalledTimes(1);
  });

  it("ConsentPrompt_Keep_AsksTheNamesQuestionFromTheNewAnswer", async () => {
    consent()
      .mockResolvedValueOnce(view())
      .mockResolvedValue(afterKeep({ state: "not-asked", asks: false, version: 2, form: "stored-data" }));
    const answer = answered();
    renderPrompt();
    await dialog(HISTORY_TITLE);

    await userEvent.click(button("Keep"));
    const names = await dialog(NAMES_TITLE);
    await waitFor(() => expect(within(names).getByRole("heading", { name: NAMES_TITLE })).toHaveFocus());
    await userEvent.click(button("Keep"));

    await gone();
    expect(answer.mock.calls).toEqual([
      [{ kind: "usage-history", action: "give", ...shown }],
      [{ kind: "agent-names", action: "give", ...shown, textVersion: 2, textForm: "stored-data" }],
    ]);
  });

  it("ConsentPrompt_KeepWithNamesAlreadyAnswered_Closes", async () => {
    consent()
      .mockResolvedValueOnce(view())
      .mockResolvedValue(afterKeep({ state: "declined", asks: false }));
    answered();
    renderPrompt();
    await dialog(HISTORY_TITLE);

    await userEvent.click(button("Keep"));

    await gone();
  });

  it("ConsentPrompt_ReadAfterKeepFails_ClosesAndDoesNotAskHistoryAgain", async () => {
    consent().mockResolvedValueOnce(view()).mockRejectedValue(new Error("made up"));
    const answer = answered();
    renderPrompt();
    await dialog(HISTORY_TITLE);

    await userEvent.click(button("Keep"));

    await gone();
    expect(answer).toHaveBeenCalledTimes(1);
  });

  it("ConsentPrompt_AnswerFails_KeepsTheQuestionOpen", async () => {
    consent().mockResolvedValue(view());
    vi.spyOn(usageHistoryApi, "answerConsent").mockRejectedValue(new Error("made up"));
    renderPrompt();
    await dialog(HISTORY_TITLE);

    await userEvent.click(button("Do not keep"));

    await waitFor(() => expect(button("Do not keep")).toBeEnabled());
    expect(screen.getByRole("dialog", { name: HISTORY_TITLE })).toBeInTheDocument();
  });
});

describe("ConsentPrompt, stored data", () => {
  it.each(["new-text-pending", "record-missing"] as const)(
    "ConsentPrompt_ReAskIn %s, ShowsFolderMonthsAndSizeAndSendsOnlyADecline",
    async (state) => {
      consent().mockResolvedValue(view({ state, form: "stored-data" }));
      const answer = answered();
      renderPrompt();
      const prompt = await dialog(HISTORY_TITLE);

      expect(await within(prompt).findByText("D:\\Example")).toBeInTheDocument();
      expect(within(prompt).getByText("Months").nextElementSibling).toHaveTextContent("3");
      expect(within(prompt).getByText("Size").nextElementSibling).toHaveTextContent("0.3 MB");

      await userEvent.click(button("Do not keep"));

      await gone();
      expect(answer.mock.calls).toEqual([
        [{ kind: "usage-history", action: "decline", ...shown, textForm: "stored-data" }],
      ]);
      expect(usageHistoryApi.clear).not.toHaveBeenCalled();
    },
  );

  it.each([
    ["the months are unknown", makeUsageHistory({ summary: { ...makeUsageHistory().summary!, months: null } }), 1],
    ["the summary is unknown", makeUsageHistory({ summary: null }), 2],
  ])("ConsentPrompt_WhenStored %s, SaysNotAvailable", async (_case, history, count) => {
    consent().mockResolvedValue(view({ state: "record-missing", form: "stored-data" }));
    vi.spyOn(usageHistoryApi, "get").mockResolvedValue(history);
    renderPrompt();
    await dialog(HISTORY_TITLE);

    expect(await screen.findAllByText("not available")).toHaveLength(count);
  });

  it("ConsentPrompt_StoredDataNotReadYet_DoesNotHoldTheButtons", async () => {
    consent().mockResolvedValue(view({ state: "record-missing", form: "stored-data" }));
    vi.spyOn(usageHistoryApi, "get").mockReturnValue(new Promise(() => {}));
    renderPrompt();
    await dialog(HISTORY_TITLE);

    expect(button("Keep")).toBeEnabled();
    expect(button("Do not keep")).toBeEnabled();
  });

  it("ConsentPrompt_NormalForm_DoesNotReadTheStoredHistory", async () => {
    consent().mockResolvedValue(view());
    renderPrompt();
    await dialog(HISTORY_TITLE);

    expect(usageHistoryApi.get).not.toHaveBeenCalled();
    expect(screen.queryByText("Months")).not.toBeInTheDocument();
  });
});

describe("ConsentPrompt, own sessions", () => {
  it("ConsentPrompt_FlagRaised_ShowsWarningAndUntickedConfirmation", async () => {
    consent().mockResolvedValue(view({}, {}, raisedFolder));
    renderPrompt();
    await dialog(HISTORY_TITLE);

    expect(screen.getByRole("note")).toHaveTextContent("A made-up warning.");
    expect(screen.getByRole("checkbox", { name: CONFIRMATION })).not.toBeChecked();
    expect(screen.queryByText(TICK_FIRST)).not.toBeInTheDocument();
  });

  it("ConsentPrompt_KeepWithoutTheTick_SaysSoAtTheBoxAndSendsNothing", async () => {
    consent().mockResolvedValue(view({}, {}, raisedFolder));
    const answer = answered();
    renderPrompt();
    await dialog(HISTORY_TITLE);

    expect(button("Keep")).toBeEnabled();
    await userEvent.click(button("Keep"));

    expect(screen.getByRole("alert")).toHaveTextContent(TICK_FIRST);
    expect(screen.getByRole("checkbox", { name: CONFIRMATION })).toHaveFocus();
    expect(answer).not.toHaveBeenCalled();
  });

  it("ConsentPrompt_KeepWithTheTick_SendsEveryRaisedKind", async () => {
    consent()
      .mockResolvedValueOnce(view({}, {}, raisedFolder))
      .mockResolvedValue(afterKeep({ state: "declined" }));
    const answer = answered();
    renderPrompt();
    await dialog(HISTORY_TITLE);

    await userEvent.click(screen.getByRole("checkbox", { name: CONFIRMATION }));
    await userEvent.click(button("Keep"));

    await gone();
    expect(answer).toHaveBeenCalledWith({
      kind: "usage-history",
      action: "give",
      ...shown,
      ownSessions: [{ source: "claude", kind: "other-owner" }],
    });
  });

  it("ConsentPrompt_NamesQuestionWithARaisedFolder_HasNoBox", async () => {
    consent().mockResolvedValue(view({ state: "given", asks: false }, { asks: true }, raisedFolder));
    renderPrompt();
    await dialog(NAMES_TITLE);

    expect(screen.queryByRole("checkbox")).not.toBeInTheDocument();
  });
});
