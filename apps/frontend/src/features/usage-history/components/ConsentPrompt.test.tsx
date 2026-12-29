import { focusManager } from "@tanstack/react-query";
import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { renderWithQuery } from "@/common/testSetup/renderHelpers";
import { ApiError } from "@/infrastructure/api";
import { usageHistoryApi, type UsageHistoryConsent } from "../api";
import { makeConsentView, makeUsageHistory } from "../testData";
import { ConsentPrompt } from "./ConsentPrompt";

type KindView = UsageHistoryConsent["usageHistory"];

const HISTORY_TITLE = "Keep your usage history";
const NAMES_TITLE = "Keep the names of agents, skills and plugins";
const CONFIRMATION = "A made-up confirmation.";
const TICK_FIRST = "Tick this box only if it is true. Without it, no new usage history is stored.";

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

const refused = (code: string) => new ApiError("made up", 409, "Conflict", null, code);
const NOT_SAVED = "Your answer was not saved, because a file could not be written. Try again.";
const CANNOT_CHECK = "A made-up cannot-check message.";
const CANNOT_SWITCH_ON = "A made-up cannot-switch-on message.";

/** The view once a raised folder cannot be checked: nothing asks, and the notices say why. */
const cannotCheck = () =>
  view(
    { asks: false },
    {},
    {
      flagRaised: true,
      confirmable: false,
      notices: [
        { id: "cannot-switch-on", text: CANNOT_SWITCH_ON },
        { id: "cannot-check", text: CANNOT_CHECK },
      ],
    },
  );

/** The window gets the focus again, with an answer old enough to be asked for again. */
const focusAgain = async (read: ReturnType<typeof consent>) => {
  const calls = read.mock.calls.length;
  const now = Date.now();
  const clock = vi.spyOn(Date, "now").mockReturnValue(now + 6_000);
  act(() => {
    focusManager.setFocused(false);
    focusManager.setFocused(true);
  });
  await waitFor(() => expect(read.mock.calls.length).toBeGreaterThan(calls));
  // Let the new answer reach the screen.
  await act(() => new Promise((resolve) => setTimeout(resolve, 20)));
  clock.mockRestore();
  focusManager.setFocused(undefined);
};

const staysClosed = () => expect(screen.findByRole("dialog", {}, { timeout: 100 })).rejects.toThrow();
const footerButtons = () => ["Keep", "Do not keep"].map((name) => screen.queryByRole("button", { name }));

describe("ConsentPrompt, a save that fails", () => {
  it("ConsentPrompt_SaveFails_ShowsTheReasonAndTryAgainSendsTheSameAnswer", async () => {
    consent().mockResolvedValue(view());
    const answer = answered().mockRejectedValueOnce(refused("answer-not-saved"));
    renderPrompt();
    await dialog(HISTORY_TITLE);

    await userEvent.click(button("Do not keep"));
    expect(await screen.findByRole("alert")).toHaveTextContent(NOT_SAVED);
    await userEvent.click(button("Try again"));

    await gone();
    expect(answer).toHaveBeenCalledTimes(2);
    expect(answer.mock.calls[1]).toEqual(answer.mock.calls[0]);
  });

  it("ConsentPrompt_TryAgainAfterAFailedKeep_SendsTheGiveWithTheTickedFolders", async () => {
    consent().mockResolvedValue(view({}, {}, raisedFolder));
    const answer = answered().mockRejectedValue(refused("answer-not-saved"));
    renderPrompt();
    await dialog(HISTORY_TITLE);

    await userEvent.click(screen.getByRole("checkbox"));
    await userEvent.click(button("Keep"));
    await userEvent.click(await screen.findByRole("button", { name: "Try again" }));

    await waitFor(() => expect(answer).toHaveBeenCalledTimes(2));
    expect(answer.mock.calls[1]).toEqual(answer.mock.calls[0]);
    expect(answer.mock.calls[1][0]).toMatchObject({ action: "give", ownSessions: [{ source: "claude" }] });
  });

  it.each(["Escape", "the Close button"])(
    "ConsentPrompt_ClosedWith %s AfterAFailedSave, SendsNothingAndDoesNotReopen",
    async (way) => {
      const read = consent().mockResolvedValue(view());
      const answer = answered().mockRejectedValue(refused("folder-not-restricted"));
      renderPrompt();
      await dialog(HISTORY_TITLE);
      await userEvent.click(button("Keep"));
      await screen.findByRole("alert");

      if (way === "Escape") await userEvent.keyboard("{Escape}");
      else await userEvent.click(button("Close"));

      await gone();
      await focusAgain(read);
      await staysClosed();
      expect(answer).toHaveBeenCalledTimes(1);
    },
  );

  it("ConsentPrompt_FailedDecline_ClosingAgainSendsNoSecondDecline", async () => {
    consent().mockResolvedValue(view());
    const answer = answered().mockRejectedValue(new ApiError("No answer.", null, "Unreachable", null, null, true));
    renderPrompt();
    await dialog(HISTORY_TITLE);

    await userEvent.keyboard("{Escape}");
    expect(await screen.findByRole("alert")).toHaveTextContent("No answer.");
    await userEvent.keyboard("{Escape}");

    await gone();
    expect(answer).toHaveBeenCalledTimes(1);
  });
});

describe("ConsentPrompt, refusals", () => {
  it("ConsentPrompt_TextOutdated_ShowsTheNewTextAndAsksAgain", async () => {
    const changed = view({ version: 2 });
    changed.usageHistory.text = {
      ...changed.usageHistory.text,
      parts: [{ label: null, text: "A newer paragraph.", strong: false }],
    };
    consent().mockResolvedValueOnce(view()).mockResolvedValue(changed);
    const answer = answered().mockRejectedValueOnce(refused("text-outdated"));
    renderPrompt();
    await dialog(HISTORY_TITLE);

    await userEvent.click(button("Do not keep"));

    expect(await screen.findByRole("alert")).toHaveTextContent("the text has changed");
    expect(screen.getByText("A newer paragraph.")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Try again" })).not.toBeInTheDocument();
    await userEvent.click(button("Do not keep"));
    await gone();
    expect(answer.mock.calls[1][0]).toMatchObject({ action: "decline", textVersion: 2 });
  });

  it("ConsentPrompt_TextOutdatedWithATickedBox_UnticksIt", async () => {
    consent().mockResolvedValue(view({}, {}, raisedFolder));
    answered().mockRejectedValue(refused("text-outdated"));
    renderPrompt();
    await dialog(HISTORY_TITLE);

    await userEvent.click(screen.getByRole("checkbox"));
    await userEvent.click(button("Keep"));

    await screen.findByText(/the text has changed/);
    expect(screen.getByRole("checkbox")).not.toBeChecked();
  });

  it("ConsentPrompt_TextOutdatedAndTheNewTextCannotBeRead_ClosesWithoutSending", async () => {
    consent().mockResolvedValueOnce(view()).mockRejectedValue(new Error("made up"));
    const answer = answered().mockRejectedValue(refused("text-outdated"));
    renderPrompt();
    await dialog(HISTORY_TITLE);

    await userEvent.click(button("Keep"));
    await screen.findByRole("button", { name: "Try again" });
    await userEvent.click(button("Close"));

    await gone();
    expect(answer).toHaveBeenCalledTimes(1);
  });

  const historyGiven = { kind: "usage-history", title: HISTORY_TITLE, first: view(), then: afterKeep() };
  const namesGiven = {
    kind: "agent-names",
    title: NAMES_TITLE,
    first: afterKeep({ asks: true }),
    then: afterKeep({ state: "given" }),
  };

  it.each([
    { ...historyGiven, refuse: "Do not keep", leave: "the Close button" },
    { ...historyGiven, refuse: "Escape", leave: "Escape" },
    { ...namesGiven, refuse: "Do not keep", leave: "Escape" },
    { ...namesGiven, refuse: "Close", leave: "the Close button" },
  ])(
    "ConsentPrompt_AlreadyGiven $kind refused by $refuse, SaysSoUntilClosedWith $leave",
    async ({ kind, title, first, then, refuse, leave }) => {
      const read = consent().mockResolvedValueOnce(first).mockResolvedValue(then);
      const answer = answered().mockRejectedValue(refused("already-given"));
      renderPrompt();
      await dialog(title);

      if (refuse === "Escape") await userEvent.keyboard("{Escape}");
      else await userEvent.click(button(refuse));

      expect(await screen.findByRole("alert")).toHaveTextContent(
        "Nothing changed, because this is already switched on. You can switch it off in Settings.",
      );
      expect(read.mock.calls.length).toBeGreaterThan(1);
      // The new reading says the question is settled, and the text stays until the user has closed it.
      expect(footerButtons()).toEqual([null, null]);
      expect(screen.getAllByRole("button", { name: "Close" })).toHaveLength(1);
      await waitFor(() => expect(button("Close")).toHaveFocus());

      if (leave === "Escape") await userEvent.keyboard("{Escape}");
      else await userEvent.click(button("Close"));

      await gone();
      // A later reading that asks again does not bring the question back.
      read.mockResolvedValue(first);
      await focusAgain(read);
      await staysClosed();
      expect(answer).toHaveBeenCalledTimes(1);
      expect(answer.mock.calls[0][0]).toMatchObject({ kind, action: "decline" });
    },
  );

  it.each(["Escape", "the Close button"])(
    "ConsentPrompt_NamesWhileHistoryIsOff_OffersOnlyCloseAnd %s SendsNothing",
    async (way) => {
      consent()
        .mockResolvedValueOnce(afterKeep({ asks: true }))
        .mockResolvedValue(view({ state: "withdrawn", asks: false }));
      const answer = answered().mockRejectedValue(refused("consent-required"));
      renderPrompt();
      await dialog(NAMES_TITLE);

      await userEvent.click(button("Keep"));

      expect(await screen.findByRole("alert")).toHaveTextContent("usage history is off");
      expect(footerButtons()).toEqual([null, null]);
      expect(screen.getAllByRole("button", { name: "Close" })).toHaveLength(1);
      await waitFor(() => expect(button("Close")).toHaveFocus());
      if (way === "Escape") await userEvent.keyboard("{Escape}");
      else await userEvent.click(button("Close"));
      await gone();
      expect(answer).toHaveBeenCalledTimes(1);
    },
  );
});

describe("ConsentPrompt, a folder that changes while it is open", () => {
  it("ConsentPrompt_FolderConfirmationRequired_ShowsAnUntickedBoxAndSaysWhy", async () => {
    consent()
      .mockResolvedValueOnce(view())
      .mockResolvedValue(view({}, {}, raisedFolder));
    const answer = answered().mockRejectedValueOnce(refused("folder-confirmation-required"));
    renderPrompt();
    await dialog(HISTORY_TITLE);

    await userEvent.click(button("Keep"));

    expect(await screen.findByRole("alert")).toHaveTextContent("Confirm that the session folders");
    expect(screen.getByRole("checkbox", { name: CONFIRMATION })).not.toBeChecked();
    await userEvent.click(screen.getByRole("checkbox"));
    await userEvent.click(button("Keep"));
    await waitFor(() => expect(answer).toHaveBeenCalledTimes(2));
    expect(answer.mock.calls[1][0]).toMatchObject({ ownSessions: [{ source: "claude", kind: "other-owner" }] });
  });

  it.each(["Escape", "the Close button"])(
    "ConsentPrompt_FolderNotConfirmable_KeepsTheReasonAnd %s SendsNothing",
    async (way) => {
      const read = consent().mockResolvedValueOnce(view()).mockResolvedValue(cannotCheck());
      const answer = answered().mockRejectedValue(refused("folder-not-confirmable"));
      renderPrompt();
      await dialog(HISTORY_TITLE);

      await userEvent.click(button("Keep"));

      expect(await screen.findByText(CANNOT_SWITCH_ON)).toBeInTheDocument();
      expect(screen.getByText(CANNOT_CHECK)).toBeInTheDocument();
      await focusAgain(read);
      expect(screen.getByText(CANNOT_CHECK)).toBeInTheDocument();
      expect(footerButtons()).toEqual([null, null]);
      expect(screen.getAllByRole("button", { name: "Close" })).toHaveLength(1);
      if (way === "Escape") await userEvent.keyboard("{Escape}");
      else await userEvent.click(button("Close"));
      await gone();
      expect(answer).toHaveBeenCalledTimes(1);
    },
  );

  it("ConsentPrompt_FolderNotConfirmableAndTheViewCannotBeRead_StillSaysWhy", async () => {
    consent().mockResolvedValueOnce(view()).mockRejectedValue(new Error("made up"));
    answered().mockRejectedValue(refused("folder-not-confirmable"));
    renderPrompt();
    await dialog(HISTORY_TITLE);

    await userEvent.click(button("Keep"));

    expect(await screen.findByRole("alert")).toHaveTextContent("a session folder cannot be checked");
    expect(footerButtons()).toEqual([null, null]);
  });

  it("ConsentPrompt_RaisedFoldersChange_UnticksTheBox", async () => {
    const another = {
      ...raisedFolder,
      raised: [...raisedFolder.raised!, { source: "copilot", kind: "owner-unknown", reason: "Unknown owner." }],
    };
    const read = consent()
      .mockResolvedValueOnce(view({}, {}, raisedFolder))
      .mockResolvedValue(view({}, {}, another));
    renderPrompt();
    await dialog(HISTORY_TITLE);
    await userEvent.click(screen.getByRole("checkbox"));

    await focusAgain(read);

    expect(screen.getByRole("checkbox")).not.toBeChecked();
  });
});

describe("ConsentPrompt, settled elsewhere", () => {
  it("ConsentPrompt_HistorySettledElsewhere_ClosesAndSendsNothing", async () => {
    const read = consent()
      .mockResolvedValueOnce(view())
      .mockResolvedValue(view({ state: "declined", asks: false }));
    const answer = answered();
    renderPrompt();
    await dialog(HISTORY_TITLE);

    await focusAgain(read);

    await gone();
    expect(answer).not.toHaveBeenCalled();
  });

  it.each([
    ["the names are answered", afterKeep({ state: "declined", asks: false })],
    ["history is no longer given", view({ state: "withdrawn", asks: false })],
  ])("ConsentPrompt_NamesQuestionWhen %s, ClosesAndSendsNothing", async (_case, next) => {
    const read = consent()
      .mockResolvedValueOnce(afterKeep({ asks: true }))
      .mockResolvedValue(next);
    const answer = answered();
    renderPrompt();
    await dialog(NAMES_TITLE);

    await focusAgain(read);

    await gone();
    expect(answer).not.toHaveBeenCalled();
  });

  it("ConsentPrompt_NamesQuestionWhenNothingAsksAnyMore_StaysOpen", async () => {
    const read = consent()
      .mockResolvedValueOnce(afterKeep({ asks: true }))
      .mockResolvedValue(afterKeep({ state: "not-asked", asks: false }));
    renderPrompt();
    await dialog(NAMES_TITLE);

    await focusAgain(read);

    expect(screen.getByRole("dialog", { name: NAMES_TITLE })).toBeInTheDocument();
  });

  it("ConsentPrompt_ViewSettledWhileAKeepIsBeingSent_StaysOpen", async () => {
    const read = consent()
      .mockResolvedValueOnce(view())
      .mockResolvedValue(view({ state: "given", asks: false }));
    vi.spyOn(usageHistoryApi, "answerConsent").mockReturnValue(new Promise(() => {}));
    renderPrompt();
    await dialog(HISTORY_TITLE);
    await userEvent.click(button("Keep"));

    await focusAgain(read);

    expect(screen.getByRole("dialog", { name: HISTORY_TITLE })).toBeInTheDocument();
  });
});

describe("ConsentPrompt, closing", () => {
  const CLOSING = "Closing this counts as Do not keep. You can change it in Settings.";

  it.each([
    ["history", view(), HISTORY_TITLE],
    ["names", afterKeep({ asks: true }), NAMES_TITLE],
  ])("ConsentPrompt_%sQuestion_SaysThatClosingDeclines", async (_name, asked, title) => {
    consent().mockResolvedValue(asked);
    renderPrompt();

    expect(within(await dialog(title)).getByText(CLOSING)).toBeInTheDocument();
  });

  it("ConsentPrompt_AfterAFailedSave_DoesNotSayThatClosingDeclines", async () => {
    // After a failed save, closing sends nothing.
    consent().mockResolvedValue(view());
    vi.spyOn(usageHistoryApi, "answerConsent").mockRejectedValue(new Error("made up"));
    renderPrompt();
    await dialog(HISTORY_TITLE);

    await userEvent.click(button("Do not keep"));

    await screen.findByRole("button", { name: "Try again" });
    expect(screen.queryByText(CLOSING)).not.toBeInTheDocument();
  });
});

describe("ConsentPrompt, a question that returns because of a new text", () => {
  const HISTORY_EARLIER = "A made-up earlier-permission message about history.";
  const NAMES_EARLIER = "A made-up earlier-permission message about names.";
  const notices = [
    { id: "history-earlier-permission", text: HISTORY_EARLIER },
    { id: "names-earlier-permission", text: NAMES_EARLIER },
  ];

  it.each([
    ["history", view({ state: "new-text-pending" }, {}, { notices }), HISTORY_TITLE, HISTORY_EARLIER, NAMES_EARLIER],
    [
      "names",
      view({ state: "given", asks: false }, { state: "new-text-pending", asks: true }, { notices }),
      NAMES_TITLE,
      NAMES_EARLIER,
      HISTORY_EARLIER,
    ],
  ])("ConsentPrompt_NewText_%s_ShowsTheMessageOfThatKindOnly", async (_kind, served, title, own, other) => {
    consent().mockResolvedValue(served);
    renderPrompt();

    const prompt = await dialog(title);

    expect(within(prompt).getByText(own)).toBeInTheDocument();
    expect(within(prompt).queryByText(other)).not.toBeInTheDocument();
  });

  it.each(["not-asked", "record-missing"] as const)("ConsentPrompt_%s_ShowsNoMessage", async (state) => {
    consent().mockResolvedValue(view({ state }));
    renderPrompt();

    const prompt = await dialog(HISTORY_TITLE);

    expect(within(prompt).queryByText(/earlier-permission message/)).not.toBeInTheDocument();
  });
});
