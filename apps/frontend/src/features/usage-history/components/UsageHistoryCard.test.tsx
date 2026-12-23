import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { renderWithQuery } from "@/common/testSetup/renderHelpers";
import { showToast } from "@/common/toast";
import { ApiError } from "@/infrastructure/api";
import { usageHistoryApi, type UsageHistory, type UsageHistoryConsent } from "../api";
import { makeConsentView, makeUsageHistory } from "../testData";
import { UsageHistoryCard } from "./UsageHistoryCard";

vi.mock("@/common/toast", () => ({ showToast: vi.fn() }));

type KindView = UsageHistoryConsent["usageHistory"];
type State = KindView["state"];

const HISTORY = "Keep usage history";
const NAMES = "Keep names of agents, skills and plugins";
const TEXT_TITLE = "Keep your usage history";
const NAMES_TITLE = "Keep the names of agents, skills and plugins";
const WITHDRAW = "Withdraw and delete";
const CANNOT_SWITCH_ON = "A made-up cannot-switch-on notice.";
const CANNOT_CHECK = "A made-up cannot-check notice.";

const view = (
  history: Partial<KindView> = {},
  names: Partial<KindView> = {},
  ownSessions: Partial<UsageHistoryConsent["ownSessions"]> = {},
): UsageHistoryConsent => {
  const base = makeConsentView();
  return {
    usageHistory: { ...base.usageHistory, state: "not-asked", ...history },
    agentNames: { ...base.agentNames, state: "not-asked", ...names },
    ownSessions: { ...base.ownSessions, ...ownSessions },
  };
};

const nothingHeld: Partial<UsageHistory> = {
  summary: { months: 0, earliestDay: null, rows: 0, bytes: 0, namesHeld: false, nameRows: 0 },
  asideConsentFiles: [],
};

const raisedFolder: Partial<UsageHistoryConsent["ownSessions"]> = {
  flagRaised: true,
  confirmable: true,
  raised: [{ source: "claude", kind: "other-owner", reason: "Another owner." }],
  block: {
    heading: "A made-up question?",
    warning: "A made-up warning.",
    confirmation: "A made-up confirmation.",
    consequence: "A made-up consequence.",
    record: "A made-up record.",
  },
};

const cannotCheck = (history: State): Partial<UsageHistoryConsent["ownSessions"]> => ({
  flagRaised: true,
  confirmable: false,
  raised: [{ source: "claude", kind: "not-local", reason: "Not local." }],
  notices: [
    ...(history === "given" ? [] : [{ id: "cannot-switch-on", text: CANNOT_SWITCH_ON }]),
    { id: "cannot-check", text: CANNOT_CHECK },
  ],
});

const serve = (consent: UsageHistoryConsent, usage: Partial<UsageHistory> = {}) => {
  vi.spyOn(usageHistoryApi, "consent").mockResolvedValue(consent);
  vi.spyOn(usageHistoryApi, "get").mockResolvedValue(makeUsageHistory(usage));
};

const answered = () => vi.spyOn(usageHistoryApi, "answerConsent").mockResolvedValue({ deleted: null });
const refusal = (code: string) => new ApiError("made up", 409, "made up", null, code);

const card = async () => {
  const region = await screen.findByRole("region", { name: "Usage history" });
  return within(region);
};
const toggle = async (name: string) => (await card()).findByRole("switch", { name });
const button = (name: string) => screen.getByRole("button", { name });
const gone = () => waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());

beforeEach(() => vi.mocked(showToast).mockReset());
afterEach(() => {
  vi.restoreAllMocks();
  window.location.hash = "";
});

describe("UsageHistoryCard, state", () => {
  it.each([
    ["not-asked", "Off: you have not answered yet."],
    ["declined", "Off: you chose not to keep this."],
    ["withdrawn", "Off: you withdrew your permission."],
    ["given", "On: you gave permission."],
    ["new-text-pending", "Off: the text has changed and waits for your answer."],
    ["new-text-declined", "Off: you did not accept the changed text."],
    ["record-missing", "Off: the record of your permission cannot be found."],
    ["record-unreadable", "Off: the record of your permission cannot be read."],
  ] as const)("Card_State_%s_IsSaidInWords", async (state, words) => {
    serve(view({ state }, { state }));
    renderWithQuery(<UsageHistoryCard />);

    for (const name of [HISTORY, NAMES]) {
      const control = await toggle(name);
      expect(control).toHaveAccessibleDescription(expect.stringContaining(words));
      expect(control.getAttribute("aria-checked")).toBe(String(state === "given"));
    }
  });

  it("Card_WhileLoading_ShowsNoSwitch", () => {
    vi.spyOn(usageHistoryApi, "consent").mockReturnValue(new Promise(() => {}));
    vi.spyOn(usageHistoryApi, "get").mockReturnValue(new Promise(() => {}));
    renderWithQuery(<UsageHistoryCard />);

    expect(screen.getByRole("status", { name: "Loading usage history" })).toBeInTheDocument();
    expect(screen.queryByRole("switch")).not.toBeInTheDocument();
  });

  it("Card_ConsentReadFails_SaysSoAndOffersARetry", async () => {
    vi.spyOn(usageHistoryApi, "consent").mockRejectedValue(new Error("made up"));
    vi.spyOn(usageHistoryApi, "get").mockResolvedValue(makeUsageHistory());
    renderWithQuery(<UsageHistoryCard />);

    expect(await screen.findByText("Could not load the usage history settings")).toBeInTheDocument();
    expect(button("Try again")).toBeInTheDocument();
    expect(screen.queryByRole("switch")).not.toBeInTheDocument();
  });

  it("Card_UsageReadFails_StillOffersWithdrawalWithoutCounts", async () => {
    const user = userEvent.setup();
    vi.spyOn(usageHistoryApi, "consent").mockResolvedValue(view({ state: "declined" }));
    vi.spyOn(usageHistoryApi, "get").mockRejectedValue(new Error("made up"));
    renderWithQuery(<UsageHistoryCard />);

    expect(await screen.findByText("Could not load the stored usage history")).toBeInTheDocument();
    await user.click(button(WITHDRAW));

    expect(screen.getByText(/deletes all stored usage history\. It cannot be undone\./)).toBeInTheDocument();
  });
});

describe("UsageHistoryCard, switching on", () => {
  const shown = {
    surface: "settings",
    textVersion: 1,
    textRevision: 1,
    textVariant: "default-folder",
    textForm: "normal",
  };

  it.each(["not-asked", "declined", "withdrawn", "new-text-pending"] as const)(
    "On_From_%s_OpensTheTextWithKeepAndCancel",
    async (state) => {
      const user = userEvent.setup();
      serve(view({ state }), nothingHeld);
      const put = answered();
      renderWithQuery(<UsageHistoryCard />);

      await user.click(await toggle(HISTORY));

      const dialog = within(await screen.findByRole("dialog", { name: TEXT_TITLE }));
      expect(dialog.getByText("An example paragraph.")).toBeInTheDocument();
      expect(button("Keep")).toHaveAttribute("data-variant", "outline");
      expect(button("Cancel")).toHaveAttribute("data-variant", "outline");
      expect(button("Keep").getAttribute("data-size")).toBe(button("Cancel").getAttribute("data-size"));
      expect(put).not.toHaveBeenCalled();
    },
  );

  it.each([
    ["Cancel", (user: ReturnType<typeof userEvent.setup>) => user.click(button("Cancel"))],
    ["X", (user: ReturnType<typeof userEvent.setup>) => user.click(button("Close"))],
    ["Esc", (user: ReturnType<typeof userEvent.setup>) => user.keyboard("{Escape}")],
    [
      "a click beside it",
      (user: ReturnType<typeof userEvent.setup>) => user.click(document.querySelector('[data-slot="dialog-overlay"]')!),
    ],
  ])("On_ClosedWith_%s_SendsNothing", async (_name, close) => {
    const user = userEvent.setup();
    serve(view());
    const put = answered();
    renderWithQuery(<UsageHistoryCard />);
    await user.click(await toggle(HISTORY));
    await screen.findByRole("dialog");

    await close(user);

    await gone();
    expect(put).not.toHaveBeenCalled();
    expect(await toggle(HISTORY)).toHaveFocus();
  });

  it("On_Keep_SendsTheShownTextFromSettingsAndClosesWithAToast", async () => {
    const user = userEvent.setup();
    serve(view(), nothingHeld);
    const put = answered();
    renderWithQuery(<UsageHistoryCard />);
    await user.click(await toggle(HISTORY));

    await user.click(await screen.findByRole("button", { name: "Keep" }));

    await gone();
    expect(put).toHaveBeenCalledExactlyOnceWith({
      ...shown,
      kind: "usage-history",
      action: "give",
      ownSessions: undefined,
    });
    expect(showToast).toHaveBeenCalledWith("success", "Usage history is on.");
  });

  it("On_Names_OpensTheNamesTextAndSendsTheNamesKind", async () => {
    const user = userEvent.setup();
    serve(view({ state: "given" }));
    const put = answered();
    renderWithQuery(<UsageHistoryCard />);

    await user.click(await toggle(NAMES));
    await screen.findByRole("dialog", { name: NAMES_TITLE });
    await user.click(button("Keep"));

    await gone();
    expect(put).toHaveBeenCalledExactlyOnceWith({
      ...shown,
      kind: "agent-names",
      action: "give",
      ownSessions: undefined,
    });
    expect(showToast).toHaveBeenCalledWith("success", "Names are kept from now on.");
  });

  it("On_TextAboutStoredData_ShowsWhereItIsBesideTheText", async () => {
    const user = userEvent.setup();
    serve(view({ state: "record-missing", form: "stored-data" }));
    renderWithQuery(<UsageHistoryCard />);

    await user.click(await toggle(HISTORY));

    expect(await screen.findByLabelText("Stored usage history")).toHaveTextContent("D:\\Example");
  });

  it("On_RaisedFolder_KeepNeedsTheTickAndSendsTheShownKinds", async () => {
    const user = userEvent.setup();
    serve(view({}, {}, raisedFolder), nothingHeld);
    const put = answered();
    renderWithQuery(<UsageHistoryCard />);
    await user.click(await toggle(HISTORY));

    await user.click(await screen.findByRole("button", { name: "Keep" }));
    expect(screen.getByRole("alert")).toHaveTextContent("Tick this box to keep your usage history.");
    expect(put).not.toHaveBeenCalled();

    await user.click(screen.getByRole("checkbox"));
    await user.click(button("Keep"));

    await gone();
    expect(put).toHaveBeenCalledExactlyOnceWith(
      expect.objectContaining({ ownSessions: [{ source: "claude", kind: "other-owner" }] }),
    );
  });

  it.each([
    ["folder-confirmation-required", "Nothing was saved. Confirm that the session folders"],
    ["text-outdated", "Nothing was saved, because the text has changed."],
    ["answer-not-saved", "Your answer was not saved, because a file could not be written."],
    ["consent-required", "Names cannot be switched on while usage history is off."],
  ])("On_KeepRefused_%s_ShowsTheReasonAndStaysOpen", async (code, words) => {
    const user = userEvent.setup();
    serve(view(), nothingHeld);
    vi.spyOn(usageHistoryApi, "answerConsent").mockRejectedValue(refusal(code));
    renderWithQuery(<UsageHistoryCard />);
    await user.click(await toggle(HISTORY));

    await user.click(await screen.findByRole("button", { name: "Keep" }));

    expect(await screen.findByRole("alert")).toHaveTextContent(words);
    expect(screen.getByRole("dialog")).toBeInTheDocument();
    expect(showToast).not.toHaveBeenCalled();
  });

  it("On_KeepRefusedBecauseAFolderCannotBeChecked_SaysWhyAndOnlyCloses", async () => {
    const user = userEvent.setup();
    serve(view(), nothingHeld);
    vi.spyOn(usageHistoryApi, "answerConsent").mockImplementation(async () => {
      vi.mocked(usageHistoryApi.consent).mockResolvedValue(view({}, {}, cannotCheck("not-asked")));
      throw refusal("folder-not-confirmable");
    });
    renderWithQuery(<UsageHistoryCard />);
    await user.click(await toggle(HISTORY));

    await user.click(await screen.findByRole("button", { name: "Keep" }));

    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent(CANNOT_SWITCH_ON);
    expect(alert).toHaveTextContent(CANNOT_CHECK);
    expect(screen.queryByRole("button", { name: "Keep" })).not.toBeInTheDocument();
    await user.click(button("Close"));
    await gone();
  });

  it("On_FolderCannotBeChecked_IsDisabledWithItsReasonsAndOffStillWorks", async () => {
    const user = userEvent.setup();
    serve(view({ state: "declined" }, {}, cannotCheck("declined")), nothingHeld);
    renderWithQuery(<UsageHistoryCard />);

    const history = await toggle(HISTORY);
    expect(history).toBeDisabled();
    expect(history).toHaveAccessibleDescription(expect.stringContaining(`${CANNOT_SWITCH_ON} ${CANNOT_CHECK}`));
    await user.click(history);
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("Off_FolderCannotBeChecked_StaysPossible", async () => {
    const user = userEvent.setup();
    serve(view({ state: "given" }, {}, cannotCheck("given")));
    const put = answered();
    renderWithQuery(<UsageHistoryCard />);

    const history = await toggle(HISTORY);
    expect(history).toBeEnabled();
    expect(await toggle(NAMES)).toBeDisabled();
    await user.click(history);
    await user.click(button("Yes, delete"));

    await waitFor(() => expect(put).toHaveBeenCalled());
  });

  it("Names_HistoryNotGiven_IsDisabledWithItsReason", async () => {
    serve(view({ state: "declined" }), nothingHeld);
    renderWithQuery(<UsageHistoryCard />);

    const names = await toggle(NAMES);

    expect(names).toBeDisabled();
    expect(names).toHaveAccessibleDescription(expect.stringContaining("Switch usage history on first."));
  });
});

describe("UsageHistoryCard, switching off", () => {
  const withdrawal = { kind: "usage-history", action: "withdraw", surface: "settings" };

  it("Off_History_WithdrawsOnlyAfterTheConfirmationWithItsCounts", async () => {
    const user = userEvent.setup();
    serve(view({ state: "given" }));
    const put = answered();
    renderWithQuery(<UsageHistoryCard />);

    await user.click(await toggle(HISTORY));
    expect(
      screen.getByText(
        "This withdraws your permission and deletes all stored usage history: 3 months, 1,200 rows, 0.3 MB. It cannot be undone.",
      ),
    ).toBeInTheDocument();
    expect(button("Yes, delete")).toHaveFocus();
    expect(put).not.toHaveBeenCalled();

    await user.click(button("Yes, delete"));

    await waitFor(() => expect(put).toHaveBeenCalledExactlyOnceWith(withdrawal));
    await waitFor(() =>
      expect(showToast).toHaveBeenCalledWith("success", "Usage history is off and the stored history is deleted."),
    );
  });

  it.each([
    ["no summary", null],
    ["unknown months", { months: null, earliestDay: null, rows: null, bytes: 1, namesHeld: false, nameRows: null }],
  ])("Off_History_%s_SaysAllStoredUsageHistory", async (_name, summary) => {
    const user = userEvent.setup();
    serve(view({ state: "given" }), { summary });
    renderWithQuery(<UsageHistoryCard />);

    await user.click(await toggle(HISTORY));

    expect(
      screen.getByText("This withdraws your permission and deletes all stored usage history. It cannot be undone."),
    ).toBeInTheDocument();
  });

  it.each([
    ["No", (user: ReturnType<typeof userEvent.setup>) => user.click(button("No"))],
    ["Esc", (user: ReturnType<typeof userEvent.setup>) => user.keyboard("{Escape}")],
  ])("Off_CancelledWith_%s_SendsNothingAndReturnsTheFocus", async (_name, cancel) => {
    const user = userEvent.setup();
    serve(view({ state: "given" }));
    const put = answered();
    renderWithQuery(<UsageHistoryCard />);
    await user.click(await toggle(HISTORY));

    await cancel(user);

    expect(screen.queryByRole("button", { name: "Yes, delete" })).not.toBeInTheDocument();
    expect(put).not.toHaveBeenCalled();
    expect(await toggle(HISTORY)).toHaveFocus();
  });

  it("Off_Names_DeletesOnlyTheNamesAfterTheConfirmation", async () => {
    const user = userEvent.setup();
    serve(view({ state: "given" }, { state: "given" }));
    const put = answered();
    renderWithQuery(<UsageHistoryCard />);

    await user.click(await toggle(NAMES));
    expect(
      screen.getByText(
        "This withdraws your permission for names and deletes 40 stored name rows. It cannot be undone.",
      ),
    ).toBeInTheDocument();
    await user.click(button("Yes, delete"));

    await waitFor(() => expect(put).toHaveBeenCalledExactlyOnceWith({ ...withdrawal, kind: "agent-names" }));
    await waitFor(() => expect(showToast).toHaveBeenCalledWith("success", "Stored names are deleted."));
  });

  it("Off_NotFinished_SaysWhatHappensNext", async () => {
    const user = userEvent.setup();
    serve(view({ state: "given" }));
    vi.spyOn(usageHistoryApi, "answerConsent").mockRejectedValue(refusal("withdrawal-not-finished"));
    renderWithQuery(<UsageHistoryCard />);

    await user.click(await toggle(HISTORY));
    await user.click(button("Yes, delete"));

    expect(await screen.findByRole("alert")).toHaveTextContent("The next start of Session Insights finishes it.");
    expect(screen.queryByRole("button", { name: "Try again" })).not.toBeInTheDocument();
    expect(showToast).not.toHaveBeenCalled();
  });

  it("Off_NotSaved_CanBeTriedAgain", async () => {
    const user = userEvent.setup();
    serve(view({ state: "given" }));
    const put = vi
      .spyOn(usageHistoryApi, "answerConsent")
      .mockRejectedValueOnce(refusal("answer-not-saved"))
      .mockResolvedValue({ deleted: null });
    renderWithQuery(<UsageHistoryCard />);

    await user.click(await toggle(HISTORY));
    await user.click(button("Yes, delete"));
    await user.click(await screen.findByRole("button", { name: "Try again" }));

    await waitFor(() => expect(put).toHaveBeenCalledTimes(2));
    await waitFor(() => expect(screen.queryByRole("alert")).not.toBeInTheDocument());
  });
});

describe("UsageHistoryCard, withdraw without the switch", () => {
  const rowsOnly = { months: 1, earliestDay: null, rows: 5, bytes: 10, namesHeld: false, nameRows: 0 };
  const asideOnly: Partial<UsageHistory> = {
    ...nothingHeld,
    asideConsentFiles: [{ name: "consents.aside.json", bytes: 0 }],
  };

  it.each([
    ["declined with only an aside file", "declined", asideOnly],
    ["record-missing with rows", "record-missing", { summary: rowsOnly, asideConsentFiles: [] }],
    ["record-unreadable with an unknown summary", "record-unreadable", { summary: null, asideConsentFiles: null }],
    ["not-asked with bytes", "not-asked", { ...nothingHeld, summary: { ...rowsOnly, rows: 0 } }],
    ["new-text-declined with nothing held", "new-text-declined", nothingHeld],
    ["new-text-pending with nothing held", "new-text-pending", nothingHeld],
  ] as [string, State, Partial<UsageHistory>][])(
    "Withdraw_%s_IsOfferedAndSendsAfterTheConfirmation",
    async (_name, state, usage) => {
      const user = userEvent.setup();
      serve(view({ state }), usage);
      const put = answered();
      renderWithQuery(<UsageHistoryCard />);

      await user.click((await card()).getByRole("button", { name: WITHDRAW }));
      expect(put).not.toHaveBeenCalled();
      await user.click(button("Yes, delete"));

      await waitFor(() =>
        expect(put).toHaveBeenCalledExactlyOnceWith({ kind: "usage-history", action: "withdraw", surface: "settings" }),
      );
    },
  );

  it.each([
    ["not-asked with nothing held", "not-asked", nothingHeld],
    ["declined with nothing held", "declined", nothingHeld],
    ["given", "given", {}],
    ["withdrawn", "withdrawn", {}],
  ] as const)("Withdraw_%s_IsNotOffered", async (_name, state, usage) => {
    serve(view({ state }), usage);
    renderWithQuery(<UsageHistoryCard />);

    await toggle(HISTORY);

    expect(screen.queryByRole("button", { name: WITHDRAW })).not.toBeInTheDocument();
  });
});

describe("UsageHistoryCard, held names", () => {
  it.each([
    [40, "40 stored name rows are held.", "deletes 40 stored name rows"],
    [1, "1 stored name row is held.", "deletes 1 stored name row."],
    [null, "Stored names are held.", "deletes all stored names"],
  ])("HeldNames_%s_ShowTheirCountAndADeleteAction", async (nameRows, held, confirmation) => {
    const user = userEvent.setup();
    serve(view({ state: "given" }, { state: "declined" }), {
      summary: { months: 1, earliestDay: null, rows: 5, bytes: 10, namesHeld: true, nameRows },
    });
    const put = answered();
    renderWithQuery(<UsageHistoryCard />);

    expect(await toggle(NAMES)).toHaveAccessibleDescription(expect.stringContaining(held));
    await user.click(button("Delete names"));
    expect(screen.getByText(new RegExp(confirmation))).toBeInTheDocument();
    await user.click(button("Yes, delete"));

    await waitFor(() =>
      expect(put).toHaveBeenCalledExactlyOnceWith({ kind: "agent-names", action: "withdraw", surface: "settings" }),
    );
  });

  it.each([
    ["names are given", "given", true],
    ["no names are held", "declined", false],
  ] as const)("HeldNames_%s_ShowsNoDeleteAction", async (_name, state, namesHeld) => {
    serve(view({ state: "given" }, { state }), {
      summary: { months: 1, earliestDay: null, rows: 5, bytes: 10, namesHeld, nameRows: namesHeld ? 4 : 0 },
    });
    renderWithQuery(<UsageHistoryCard />);

    await toggle(NAMES);

    expect(screen.queryByRole("button", { name: "Delete names" })).not.toBeInTheDocument();
  });
});

const PAUSED = "A made-up paused notice.";
const RESUME = "A made-up resume notice.";
const NOT_WHILE_PAUSED = "A made-up not-while-paused notice.";
const WITHOUT_RECORD = "A made-up stored-without-record notice.";

const paused = (confirmable = true): Partial<UsageHistoryConsent["ownSessions"]> => ({
  ...raisedFolder,
  confirmable,
  block: confirmable ? raisedFolder.block : null,
  paused: true,
  raised: [
    { source: "claude", kind: "other-owner", reason: "Another owner." },
    { source: "copilot", kind: "owner-unknown", reason: "Unknown owner." },
  ],
  notices: [
    { id: "paused", text: PAUSED },
    ...(confirmable ? [{ id: "resume", text: RESUME }] : []),
    { id: "not-while-paused", text: NOT_WHILE_PAUSED },
    { id: "stored-without-record", text: WITHOUT_RECORD },
  ],
});

const timesShown = async (text: string) =>
  (await screen.findByRole("region", { name: "Usage history" })).textContent.split(text).length - 1;

describe("UsageHistoryCard, notices", () => {
  it("Notices_Paused_SaysSoAndHowToResume", async () => {
    serve(view({ state: "given" }, {}, paused()));
    renderWithQuery(<UsageHistoryCard />);

    const note = await (await card()).findByRole("note");

    expect(note).toHaveTextContent(PAUSED);
    expect(note).toHaveTextContent(RESUME);
    expect(within(note).getByRole("button", { name: "Resume" })).toBeEnabled();
  });

  it("Notices_PausedWithAFolderThatCannotBeChecked_HaveNoResumeButton", async () => {
    serve(view({ state: "given" }, {}, paused(false)));
    renderWithQuery(<UsageHistoryCard />);

    expect(await (await card()).findByRole("note")).toHaveTextContent(PAUSED);
    expect(screen.queryByRole("button", { name: "Resume" })).not.toBeInTheDocument();
  });

  it("Notices_ShownElsewhereOnTheCard_AreLeftOut", async () => {
    serve(view({ state: "given" }, {}, paused()));
    renderWithQuery(<UsageHistoryCard />);
    await (await card()).findByRole("note");

    expect(await timesShown(NOT_WHILE_PAUSED)).toBe(0);
    expect(await timesShown(WITHOUT_RECORD)).toBe(0);
  });

  it("Resume_OpensTheWholeTextAndSendsANewGiveWithEveryRaisedKind", async () => {
    const user = userEvent.setup();
    serve(view({ state: "given" }, {}, paused()));
    const put = answered();
    renderWithQuery(<UsageHistoryCard />);

    await user.click(await (await card()).findByRole("button", { name: "Resume" }));
    const dialog = within(await screen.findByRole("dialog", { name: TEXT_TITLE }));
    expect(dialog.getByText("An example paragraph.")).toBeInTheDocument();
    expect(put).not.toHaveBeenCalled();
    await user.click(dialog.getByRole("checkbox"));
    await user.click(button("Keep"));

    await gone();
    expect(put).toHaveBeenCalledExactlyOnceWith(
      expect.objectContaining({
        kind: "usage-history",
        action: "give",
        surface: "settings",
        ownSessions: [
          { source: "claude", kind: "other-owner" },
          { source: "copilot", kind: "owner-unknown" },
        ],
      }),
    );
    expect(showToast).toHaveBeenCalledWith("success", "Usage history is on.");
  });

  it("Resume_AfterAKeep_MovesTheFocusToTheHistorySwitch", async () => {
    const user = userEvent.setup();
    serve(view({ state: "given" }, {}, paused()));
    // The answer ends the pause, so the button that opened the text is gone when the dialog closes.
    vi.spyOn(usageHistoryApi, "answerConsent").mockImplementation(() => {
      vi.spyOn(usageHistoryApi, "consent").mockResolvedValue(view({ state: "given" }));
      return Promise.resolve({ deleted: null });
    });
    renderWithQuery(<UsageHistoryCard />);

    await user.click(await (await card()).findByRole("button", { name: "Resume" }));
    await user.click(within(await screen.findByRole("dialog")).getByRole("checkbox"));
    await user.click(button("Keep"));

    await gone();
    await waitFor(() => expect(screen.queryByRole("button", { name: "Resume" })).not.toBeInTheDocument());
    expect(await toggle(HISTORY)).toHaveFocus();
  });

  it("Resume_Cancelled_ReturnsTheFocusToResume", async () => {
    const user = userEvent.setup();
    serve(view({ state: "given" }, {}, paused()));
    renderWithQuery(<UsageHistoryCard />);

    await user.click(await (await card()).findByRole("button", { name: "Resume" }));
    await screen.findByRole("dialog");
    await user.click(button("Cancel"));

    await gone();
    expect(button("Resume")).toHaveFocus();
  });

  it.each([
    ["history not given", view({ state: "declined" }, {}, cannotCheck("declined"))],
    ["history given, names off", view({ state: "given" }, {}, cannotCheck("given"))],
    ["history and names given", view({ state: "given" }, { state: "given" }, cannotCheck("given"))],
  ])("Notices_CannotCheck_With_%s_IsSaidOnce", async (_name, consent) => {
    serve(consent, nothingHeld);
    renderWithQuery(<UsageHistoryCard />);
    await toggle(HISTORY);

    expect(await timesShown(CANNOT_CHECK)).toBe(1);
  });

  it.each([
    ["dataRootConfigured", "The data folder is a folder you configured, not the default one."],
    [
      "dataRootSynchronised",
      "The data folder looks synchronised. If a sync client manages it, that client copies the files in it to its cloud.",
    ],
    [
      "dataRootNetwork",
      "The data folder is a network location, so its files are written to the computer or device that holds it.",
    ],
    [
      "sourceOrConfigFolderConfigured",
      "A session or configuration folder that Session Insights reads is set to another place than the default one.",
    ],
    [
      "processUserDiffersFromSourceOwner",
      "Session Insights runs under another Windows account than the one that owns a session folder it reads.",
    ],
  ] as const)("Folder_%s_IsSaidOnTheCard", async (flag, words) => {
    serve(view(), { folderFlags: { ...makeUsageHistory().folderFlags, [flag]: true } });
    renderWithQuery(<UsageHistoryCard />);

    expect(await (await card()).findByRole("note")).toHaveTextContent(words);
  });

  it("Notices_NothingRaised_ShowsNone", async () => {
    serve(view({ state: "given" }));
    renderWithQuery(<UsageHistoryCard />);
    await toggle(HISTORY);

    expect(screen.queryByRole("note")).not.toBeInTheDocument();
  });
});
