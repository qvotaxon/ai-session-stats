import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { renderWithQuery } from "@/common/testSetup/renderHelpers";
import { showToast } from "@/common/toast";
import { ApiError } from "@/infrastructure/api";
import { saveBlob } from "@/lib/download";
import { usageHistoryApi, type UsageHistory, type UsageHistoryConsent } from "../api";
import { makeConsentView, makeUsageHistory } from "../testData";
import { UsageHistoryCard } from "./UsageHistoryCard";

vi.mock("@/common/toast", () => ({ showToast: vi.fn() }));
vi.mock("@/lib/download", () => ({ saveBlob: vi.fn() }));

type KindView = UsageHistoryConsent["usageHistory"];
type State = KindView["state"];

const HISTORY = "Keep usage history";
const NAMES = "Keep names of subagents, skills and plugins";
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

beforeEach(() => {
  vi.mocked(showToast).mockReset();
  vi.mocked(saveBlob).mockReset();
});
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
    expect(showToast).toHaveBeenCalledWith("success", "Names are kept, also from earlier sessions.");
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
    expect(screen.getByRole("alert")).toHaveTextContent(
      "Tick this box only if it is true. Without it, no new usage history is stored.",
    );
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
    expect(alert).toHaveTextContent("Claude Code: Not local.");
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
    expect(history).toHaveAccessibleDescription(expect.stringContaining("See the warning above."));
    expect(history).not.toHaveAccessibleDescription(expect.stringContaining(CANNOT_CHECK));
    const warning = screen.getByRole("note");
    expect(warning).toHaveTextContent(CANNOT_SWITCH_ON);
    expect(warning).toHaveTextContent(CANNOT_CHECK);
    await user.click(history);
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("On_NamesWithAFolderThatCannotBeChecked_PointsAtTheWarning", async () => {
    serve(view({ state: "given" }, {}, cannotCheck("given")), nothingHeld);
    renderWithQuery(<UsageHistoryCard />);

    const names = await toggle(NAMES);

    expect(names).toBeDisabled();
    expect(names).toHaveAccessibleDescription(expect.stringContaining("See the warning above."));
    expect(await toggle(HISTORY)).not.toHaveAccessibleDescription(expect.stringContaining("See the warning above."));
    expect(screen.getByRole("note")).toHaveTextContent(CANNOT_CHECK);
  });

  it("Notices_CannotCheck_ListsTheFolderReasonsThatCannotBeConfirmed", async () => {
    const raised = [
      { source: "claude", kind: "not-local", reason: "Not local." },
      { source: "copilot", kind: "not-fully-qualified", reason: "Not a full path." },
      { source: "copilot", kind: "other-owner", reason: "Another owner." },
    ];
    serve(view({ state: "declined" }, {}, { ...cannotCheck("declined"), raised }), nothingHeld);
    renderWithQuery(<UsageHistoryCard />);
    await toggle(HISTORY);

    const warning = screen.getByRole("note");

    expect(warning).toHaveTextContent("Claude Code: Not local.");
    expect(warning).toHaveTextContent("Copilot CLI: Not a full path.");
    expect(warning).not.toHaveTextContent("Another owner.");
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
    const summary = { months: 3, earliestDay: null, rows: 1200, bytes: 345_678, namesHeld: false, nameRows: 0 };
    serve(view({ state: "given" }), { summary });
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
    ["names given", { state: "given" }, false],
    ["names held", { state: "declined" }, true],
  ] as const)("Off_History_With%s_SaysTheNamesGoToo", async (_name, names, namesHeld) => {
    const user = userEvent.setup();
    const summary = { months: 3, earliestDay: null, rows: 1200, bytes: 300_000, namesHeld, nameRows: 40 };
    serve(view({ state: "given" }, names), { summary });
    renderWithQuery(<UsageHistoryCard />);

    await user.click(await toggle(HISTORY));

    expect(
      screen.getByText(
        "This withdraws your permission, also for names, and deletes all stored usage history: 3 months, 1,200 rows, 0.3 MB and the stored names. It cannot be undone.",
      ),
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

    expect(await screen.findByRole("alert")).toHaveTextContent("Session Insights also tries again at its next start.");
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
    ["names", "given", "withdrawn", "Session Insights tries to delete them again at its next start."],
    ["history", "withdrawn", "declined", "Choose Clear to delete them."],
  ] as const)("HeldNames_%sWithdrawn_SayTheNextStartDeletesThem", async (_name, history, names, next) => {
    serve(view({ state: history }, { state: names }), {
      summary: { months: 1, earliestDay: null, rows: 5, bytes: 10, namesHeld: true, nameRows: 40 },
    });
    renderWithQuery(<UsageHistoryCard />);

    expect(await toggle(NAMES)).toHaveAccessibleDescription(
      expect.stringContaining(`40 stored name rows are held. ${next}`),
    );
    expect(await toggle(NAMES)).not.toHaveAccessibleDescription(expect.stringContaining("until you delete"));
  });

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

describe("UsageHistoryCard, a record that cannot be used and a withdrawal that is not saved", () => {
  const notices = (id: string) => ({
    notices: [{ id, text: `A made-up ${id} notice.` }],
  });

  it.each([
    ["withdrawn", "deletion-unfinished"],
    ["withdrawn", "deletion-unknown"],
    ["given", "withdrawal-not-saved"],
    ["given", "names-withdrawal-not-saved"],
  ] as const)("Card_%s_%s_ShowsTheNoticeOfTheServerOnLoad", async (state, id) => {
    serve(view({ state }, {}, notices(id)));
    renderWithQuery(<UsageHistoryCard />);

    expect(await (await card()).findByText(`A made-up ${id} notice.`)).toBeInTheDocument();
  });

  it.each(["record-cannot-open", "record-newer"])("Switches_%s_AreUnavailableAndPromiseNoText", async (id) => {
    serve(view({ state: "record-unreadable" }, { state: "record-unreadable" }, notices(id)));
    renderWithQuery(<UsageHistoryCard />);

    for (const name of [HISTORY, NAMES]) {
      const control = await toggle(name);
      expect(control).toBeDisabled();
      expect(control).toHaveAccessibleDescription(expect.stringContaining("See the warning above."));
      expect(control).not.toHaveAccessibleDescription(expect.stringContaining("Switching on shows the text"));
    }
    expect(button("Withdraw and delete")).toBeEnabled();
  });

  it("Off_WithdrawalNotSaved_SaysSoAndOffersAnotherTry", async () => {
    const user = userEvent.setup();
    serve(view({ state: "given" }));
    vi.spyOn(usageHistoryApi, "answerConsent").mockRejectedValue(refusal("withdrawal-not-saved"));
    renderWithQuery(<UsageHistoryCard />);

    await user.click(await toggle(HISTORY));
    await user.click(button("Yes, delete"));

    expect(await screen.findByRole("alert")).toHaveTextContent("stores no new usage history until it restarts");
    expect(button("Try again")).toBeInTheDocument();
  });

  it("Card_WithdrawnAndNothingHeld_SaysNothingAboutDeleting", async () => {
    serve(view({ state: "withdrawn" }));
    renderWithQuery(<UsageHistoryCard />);

    await toggle(HISTORY);

    expect(screen.queryByText(/deleted yet|whether everything is deleted/)).not.toBeInTheDocument();
  });

  it.each(["record-cannot-open", "record-newer"])("Card_%s_OffersNoRemoveAndNoGive", async (id) => {
    serve(view({ state: "record-unreadable" }, { state: "record-unreadable" }, notices(id)));
    renderWithQuery(<UsageHistoryCard />);

    expect(await (await card()).findByText(`A made-up ${id} notice.`)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Remove stored|Give permission/ })).not.toBeInTheDocument();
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
    // Not among the warnings: it stands once, beside Clear.
    expect(within(await (await card()).findByRole("note")).queryByText(WITHOUT_RECORD)).not.toBeInTheDocument();
    expect(await timesShown(WITHOUT_RECORD)).toBe(1);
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

const HELD_ONE =
  "1 session is no longer updated, so that none of its usage is counted twice. Its figures up to its last update are kept.";
const UNREADABLE = "Usage history cannot be updated because one of its files cannot be read. Nothing was deleted.";
const CLEARED = "Your usage history is cleared.";
const NOTHING_TO_CLEAR = "There is nothing to clear.";
const CLEAR_QUESTION =
  "This deletes all stored usage history: 3 months, 1,200 rows, 0.3 MB and the stored names. Older sessions are not added again unless you switch usage history off and on. It cannot be undone.";

const facts = async () => (await card()).findByLabelText("What is stored");
const clearButton = async () => (await card()).findByRole("button", { name: "Clear" });
const cleared = (result: "done" | "nothing-to-clear" = "done") =>
  vi.spyOn(usageHistoryApi, "clear").mockResolvedValue(result);

/** A muted line says something without asking for anything: no icon, control or status colour. */
const expectMutedLine = (element: HTMLElement) => {
  expect(element).toHaveClass("text-muted-foreground");
  expect(element.querySelector("svg, button, a")).toBeNull();
  expect(element.closest('[data-slot="alert"]')).toBeNull();
};

describe("UsageHistoryCard, storage", () => {
  it.each(["not-asked", "declined", "withdrawn", "given", "new-text-pending", "record-missing"] as const)(
    "Storage_%s_ShowsFolderMonthsRowsAndSize",
    async (state) => {
      serve(view({ state }));
      renderWithQuery(<UsageHistoryCard />);

      expect(await facts()).toHaveTextContent("FolderD:\\ExampleMonths3Rows1,200Size0.3 MB");
    },
  );

  it("Storage_UnknownSummary_SaysNotAvailableAndNeverZero", async () => {
    serve(view({ state: "given" }), { summary: null });
    renderWithQuery(<UsageHistoryCard />);

    expect(await facts()).toHaveTextContent("Monthsnot availableRowsnot availableSizenot available");
  });

  it("HeldSessions_One_SaysSoInAMutedLine", async () => {
    serve(view({ state: "given" }), { heldSessions: 1 });
    renderWithQuery(<UsageHistoryCard />);

    expectMutedLine(await (await card()).findByText(HELD_ONE));
  });

  it("HeldSessions_Several_SayTheirNumber", async () => {
    serve(view({ state: "given" }), { heldSessions: 1234 });
    renderWithQuery(<UsageHistoryCard />);

    expectMutedLine(
      await (
        await card()
      ).findByText(
        "1,234 sessions are no longer updated, so that none of their usage is counted twice. Their figures up to their last update are kept.",
      ),
    );
  });

  it.each([
    ["0", 0],
    ["absent", undefined],
  ])("HeldSessions_%s_ShowNoLine", async (_name, heldSessions) => {
    serve(view({ state: "given" }), { heldSessions });
    renderWithQuery(<UsageHistoryCard />);
    await facts();

    expect(screen.queryByText(/no longer updated/)).not.toBeInTheDocument();
  });

  it("UnreadableStore_SaysSoAndKeepsClearAndWithdraw", async () => {
    serve(view({ state: "declined" }), { storeUnreadable: true });
    renderWithQuery(<UsageHistoryCard />);

    expectMutedLine(await (await card()).findByText(UNREADABLE));
    expect(await clearButton()).toBeEnabled();
    expect(button(WITHDRAW)).toBeEnabled();
    expect(screen.queryByRole("img")).not.toBeInTheDocument();
    expect(screen.queryByText(/trend/i)).not.toBeInTheDocument();
  });

  it("UnreadableStore_WithAnUnfinishedClear_DoesNotSayNothingWasDeleted", async () => {
    serve(view({ state: "given" }), { storeUnreadable: true, clearPending: true, summary: null });
    renderWithQuery(<UsageHistoryCard />);
    await (await card()).findByRole("button", { name: "Try again" });

    expect(screen.queryByText(UNREADABLE)).not.toBeInTheDocument();
  });

  it("UnreadableExcludedSessions_NamesTheFile", async () => {
    serve(view({ state: "given" }), { excludedSessionsUnreadable: true });
    renderWithQuery(<UsageHistoryCard />);

    expectMutedLine(await (await card()).findByText(`${UNREADABLE} Repair or remove the file excluded-sessions.json.`));
  });

  it("UnreadableStoreAndExcludedSessions_NamesNoFile", async () => {
    serve(view({ state: "given" }), { storeUnreadable: true, excludedSessionsUnreadable: true });
    renderWithQuery(<UsageHistoryCard />);

    expectMutedLine(await (await card()).findByText(UNREADABLE));
    expect(screen.queryByText(/excluded-sessions\.json/)).not.toBeInTheDocument();
  });

  it("StoredWithoutRecord_IsOneMutedLine", async () => {
    serve(view({ state: "record-missing" }, {}, { notices: [{ id: "stored-without-record", text: WITHOUT_RECORD }] }));
    renderWithQuery(<UsageHistoryCard />);

    expectMutedLine(await (await card()).findByText(WITHOUT_RECORD));
    expect(screen.queryByRole("note")).not.toBeInTheDocument();
  });

  it.each([
    ["declined", "Withdrawing usage history deletes it."],
    ["given", "Withdrawing usage history deletes it."],
    ["withdrawn", "Clear deletes it."],
  ] as const)("AsideFile_%s_IsSaidWithoutAnActionOfItsOwn", async (state, how) => {
    serve(view({ state }), { asideConsentFiles: [{ name: "consents.aside.json", bytes: 1 }] });
    renderWithQuery(<UsageHistoryCard />);

    const line = await (
      await card()
    ).findByText(`A copy of a consent file that was put aside is in the data folder. ${how}`);

    expectMutedLine(line);
    expect(screen.queryByText("consents.aside.json")).not.toBeInTheDocument();
  });

  it("AsideFile_None_ShowsNoLine", async () => {
    serve(view());
    renderWithQuery(<UsageHistoryCard />);
    await facts();

    expect(screen.queryByText(/put aside/)).not.toBeInTheDocument();
  });
});

describe("UsageHistoryCard, Clear", () => {
  it("Clear_SendsDeleteOnlyAfterTheConfirmation", async () => {
    const user = userEvent.setup();
    serve(view({ state: "given" }));
    const clear = cleared();
    renderWithQuery(<UsageHistoryCard />);

    await user.click(await clearButton());
    expect(screen.getByText(CLEAR_QUESTION)).toBeInTheDocument();
    expect(button("Yes, clear")).toHaveFocus();
    expect(clear).not.toHaveBeenCalled();

    await user.click(button("Yes, clear"));

    await waitFor(() => expect(clear).toHaveBeenCalledTimes(1));
  });

  it("Clear_UnknownCounts_SaysAllStoredUsageHistory", async () => {
    const user = userEvent.setup();
    serve(view({ state: "given" }), { summary: null });
    renderWithQuery(<UsageHistoryCard />);

    await user.click(await clearButton());

    expect(
      screen.getByText(
        "This deletes all stored usage history and the stored names. Older sessions are not added again unless you switch usage history off and on. It cannot be undone.",
      ),
    ).toBeInTheDocument();
  });

  it.each([
    ["No", (user: ReturnType<typeof userEvent.setup>) => user.click(button("No"))],
    ["Esc", (user: ReturnType<typeof userEvent.setup>) => user.keyboard("{Escape}")],
  ])("Clear_CancelledWith_%s_SendsNothingAndReturnsTheFocus", async (_name, cancel) => {
    const user = userEvent.setup();
    serve(view({ state: "given" }));
    const clear = cleared();
    renderWithQuery(<UsageHistoryCard />);
    await user.click(await clearButton());

    await cancel(user);

    expect(screen.queryByRole("button", { name: "Yes, clear" })).not.toBeInTheDocument();
    expect(clear).not.toHaveBeenCalled();
    expect(await clearButton()).toHaveFocus();
  });

  it("Clear_NothingToClear_IsShownDisabledWithItsReason", async () => {
    serve(view(), {
      ...nothingHeld,
      actions: { ...makeUsageHistory().actions, clear: { available: false, reason: "nothing-to-clear" } },
    });
    renderWithQuery(<UsageHistoryCard />);

    const clear = await clearButton();

    expect(clear).toBeDisabled();
    expect(clear).toHaveAccessibleDescription(expect.stringContaining(NOTHING_TO_CLEAR));
  });

  it.each([
    ["done", CLEARED],
    ["nothing-to-clear", "There was nothing to clear."],
  ] as const)("Clear_%s_SaysSoTakesTheFocusAndReadsConsentAgain", async (result, words) => {
    const user = userEvent.setup();
    serve(view({ state: "given" }));
    cleared(result);
    renderWithQuery(<UsageHistoryCard />);
    await user.click(await clearButton());
    const reads = vi.mocked(usageHistoryApi.consent).mock.calls.length;

    await user.click(button("Yes, clear"));

    const outcome = (await screen.findByText(words)).closest('[data-slot="alert"]');
    await waitFor(() => expect(vi.mocked(usageHistoryApi.consent).mock.calls.length).toBeGreaterThan(reads));
    await facts();
    expect(outcome).toHaveFocus();
  });

  it("Clear_Failed_AsksTheSameConfirmationAgain", async () => {
    const user = userEvent.setup();
    serve(view({ state: "given" }));
    const clear = vi
      .spyOn(usageHistoryApi, "clear")
      .mockRejectedValueOnce(refusal("clear-failed"))
      .mockResolvedValue("done");
    renderWithQuery(<UsageHistoryCard />);
    await user.click(await clearButton());
    await user.click(button("Yes, clear"));

    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent("Nothing was cleared, because a file could not be changed.");
    await waitFor(() => expect(alert.parentElement).toHaveFocus());
    await user.click(button("Try again"));

    expect(screen.getByText(CLEAR_QUESTION)).toBeInTheDocument();
    expect(clear).toHaveBeenCalledTimes(1);
    await user.click(button("Yes, clear"));
    expect(await screen.findByText(CLEARED)).toBeInTheDocument();
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("Clear_WithdrawalNotFinished_HasItsOwnTextWithoutHandSteps", async () => {
    const user = userEvent.setup();
    serve(view({ state: "withdrawn" }));
    vi.spyOn(usageHistoryApi, "clear").mockRejectedValue(refusal("withdrawal-not-finished"));
    renderWithQuery(<UsageHistoryCard />);
    await user.click(await clearButton());
    await user.click(button("Yes, clear"));

    expect(await screen.findByRole("alert")).toHaveTextContent("Session Insights also tries again at its next start.");
    expect(screen.queryByRole("heading", { name: "Delete the files yourself" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Try again" })).not.toBeInTheDocument();
  });

  it("Clear_NotFinished_ShowsTheNoticeAndTryAgainClearsWithOneClick", async () => {
    const user = userEvent.setup();
    serve(view({ state: "given" }));
    const clear = vi.spyOn(usageHistoryApi, "clear").mockImplementationOnce(() => {
      vi.mocked(usageHistoryApi.get).mockResolvedValue(makeUsageHistory({ clearPending: true, summary: null }));
      return Promise.reject(refusal("clear-not-finished"));
    });
    renderWithQuery(<UsageHistoryCard />);
    await user.click(await clearButton());
    await user.click(button("Yes, clear"));
    const again = await screen.findByRole("button", { name: "Try again" });
    expect(screen.queryByRole("heading", { name: "Delete the files yourself" })).not.toBeInTheDocument();
    const reads = vi.mocked(usageHistoryApi.consent).mock.calls.length;
    clear.mockImplementationOnce(() => {
      vi.mocked(usageHistoryApi.get).mockResolvedValue(makeUsageHistory());
      return Promise.resolve("done");
    });

    await user.click(again);

    const outcome = await screen.findByText(CLEARED);
    await waitFor(() => expect(vi.mocked(usageHistoryApi.consent).mock.calls.length).toBeGreaterThan(reads));
    await facts();
    expect(outcome.closest('[data-slot="alert"]')).toHaveFocus();
    expect(screen.queryByRole("button", { name: "Try again" })).not.toBeInTheDocument();
    expect(screen.queryByText("The Clear is not finished.")).not.toBeInTheDocument();
  });
});

describe("UsageHistoryCard, focus after a deletion", () => {
  /** After the answer, the server reports the history as withdrawn and nothing stored. */
  const deletes = (after: UsageHistoryConsent, usage: Partial<UsageHistory> = nothingHeld) =>
    vi.spyOn(usageHistoryApi, "answerConsent").mockImplementation(() => {
      vi.mocked(usageHistoryApi.consent).mockResolvedValue(after);
      vi.mocked(usageHistoryApi.get).mockResolvedValue(makeUsageHistory(usage));
      return Promise.resolve({ deleted: null });
    });

  const confirmAndWaitForGone = async (user: ReturnType<typeof userEvent.setup>, name: string) => {
    await user.click((await card()).getByRole("button", { name }));
    await user.click(button("Yes, delete"));
    await waitFor(() => expect(screen.queryByRole("button", { name })).not.toBeInTheDocument());
  };

  it("WithdrawAndDelete_MovesTheFocusToTheHistorySwitch", async () => {
    const user = userEvent.setup();
    serve(view({ state: "declined" }));
    deletes(view({ state: "withdrawn" }));
    renderWithQuery(<UsageHistoryCard />);
    await toggle(HISTORY);

    await confirmAndWaitForGone(user, WITHDRAW);

    const history = await toggle(HISTORY);
    await waitFor(() => expect(history).toHaveFocus());
  });

  it("WithdrawAndDelete_WithBothSwitchesOff_MovesTheFocusToTheCard", async () => {
    const user = userEvent.setup();
    serve(view({ state: "declined" }, {}, cannotCheck("declined")));
    deletes(view({ state: "withdrawn" }, {}, cannotCheck("withdrawn")));
    renderWithQuery(<UsageHistoryCard />);
    await toggle(HISTORY);

    await confirmAndWaitForGone(user, WITHDRAW);

    await waitFor(() => expect(document.getElementById("usage-history")).toHaveFocus());
  });

  it("DeleteNames_MovesTheFocusToTheNamesSwitch", async () => {
    const user = userEvent.setup();
    serve(view({ state: "given" }, { state: "declined" }));
    deletes(view({ state: "given" }, { state: "withdrawn" }));
    renderWithQuery(<UsageHistoryCard />);
    await toggle(HISTORY);

    await confirmAndWaitForGone(user, "Delete names");

    const names = await toggle(NAMES);
    await waitFor(() => expect(names).toHaveFocus());
  });

  it("DeleteNames_WithHistoryOff_MovesTheFocusToTheHistorySwitch", async () => {
    const user = userEvent.setup();
    serve(view({ state: "declined" }, { state: "declined" }));
    deletes(view({ state: "declined" }, { state: "withdrawn" }));
    renderWithQuery(<UsageHistoryCard />);
    await toggle(HISTORY);

    await confirmAndWaitForGone(user, "Delete names");

    const history = await toggle(HISTORY);
    await waitFor(() => expect(history).toHaveFocus());
  });
});

const COPY_NOTE = "A saved file is a copy that Session Insights cannot protect.";
const EXPORT_NAME = /^usage-history-export-\d{4}-\d{2}-\d{2}\.json$/;

const exportButton = async () => (await card()).findByRole("button", { name: "Export" });

/** A save picker that hands out a made-up file, and what is written to it. */
const picker = () => {
  const writable = { write: vi.fn(async () => {}), close: vi.fn(async () => {}), abort: vi.fn(async () => {}) };
  const file = { createWritable: async () => writable };
  const show = vi.fn<(options: { suggestedName: string }) => Promise<typeof file>>(async () => file);
  vi.stubGlobal("showSaveFilePicker", show);
  return { show, writable };
};
const exported = () => vi.spyOn(usageHistoryApi, "exportCopy").mockResolvedValue(new Blob(["{}"]));

describe("UsageHistoryCard, export", () => {
  afterEach(() => vi.unstubAllGlobals());

  it("Export_SaysThatASavedFileIsAnUnprotectedCopy", async () => {
    serve(view({ state: "given" }));
    renderWithQuery(<UsageHistoryCard />);

    expect(await exportButton()).toHaveAccessibleDescription(expect.stringContaining(COPY_NOTE));
  });

  it.each([
    ["an unreadable store", { storeUnreadable: true, summary: null }],
    ["an unfinished Clear", { clearPending: true, summary: null }],
    [
      "nothing stored",
      {
        ...nothingHeld,
        actions: {
          clear: { available: false, reason: "nothing-to-clear" },
          newProjectKey: { available: false, reason: "history-not-recording" },
        },
      },
    ],
  ])("Export_With_%s_IsAvailable", async (_name, usage) => {
    serve(view({ state: "given" }), usage);
    renderWithQuery(<UsageHistoryCard />);

    expect(await exportButton()).toBeEnabled();
  });

  it("Export_AsksWhereToSaveBeforeItFetches_ThenWrites", async () => {
    const user = userEvent.setup();
    serve(view({ state: "given" }));
    const { show, writable } = picker();
    const fetch = exported();
    renderWithQuery(<UsageHistoryCard />);

    await user.click(await exportButton());

    await waitFor(() => expect(writable.close).toHaveBeenCalled());
    expect(show.mock.invocationCallOrder[0]).toBeLessThan(fetch.mock.invocationCallOrder[0]);
    expect(show).toHaveBeenCalledExactlyOnceWith(
      expect.objectContaining({ suggestedName: expect.stringMatching(EXPORT_NAME) }),
    );
    expect(writable.write).toHaveBeenCalledExactlyOnceWith(expect.any(Blob));
    expect(saveBlob).not.toHaveBeenCalled();
    await waitFor(() => expect(showToast).toHaveBeenCalledWith("success", "The copy is saved."));
  });

  it("Export_PickerCancelled_SendsNoRequestAndSaysNothing", async () => {
    const user = userEvent.setup();
    serve(view({ state: "given" }));
    const { show } = picker();
    show.mockRejectedValue(new DOMException("made up", "AbortError"));
    const fetch = exported();
    renderWithQuery(<UsageHistoryCard />);

    await user.click(await exportButton());

    await waitFor(async () => expect(await exportButton()).not.toHaveAttribute("aria-busy"));
    expect(show).toHaveBeenCalled();
    expect(fetch).not.toHaveBeenCalled();
    expect(showToast).not.toHaveBeenCalled();
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("Export_WithoutAPicker_DownloadsTheFile", async () => {
    const user = userEvent.setup();
    serve(view({ state: "given" }));
    exported();
    renderWithQuery(<UsageHistoryCard />);

    await user.click(await exportButton());

    await waitFor(() =>
      expect(saveBlob).toHaveBeenCalledExactlyOnceWith(expect.any(Blob), expect.stringMatching(EXPORT_NAME)),
    );
    expect(showToast).toHaveBeenCalledWith("success", "The copy is downloaded.");
  });

  it.each([
    [refusal("unused"), "The copy was not made, because a file could not be read."],
    [new ApiError("made up", 500, "made up", null), "The copy was not made."],
  ])("Export_Fails_%#_SaysTheChosenFileMayBeEmptyAndCanBeTriedAgain", async (error, words) => {
    const user = userEvent.setup();
    serve(view({ state: "given" }));
    const { show, writable } = picker();
    const fetch = vi.spyOn(usageHistoryApi, "exportCopy").mockRejectedValue(error);
    renderWithQuery(<UsageHistoryCard />);

    await user.click(await exportButton());

    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent(`${words} The file you chose may be empty.`);
    expect(writable.write).not.toHaveBeenCalled();
    expect(showToast).not.toHaveBeenCalled();
    fetch.mockResolvedValue(new Blob(["{}"]));
    await user.click(within(alert).getByRole("button", { name: "Try again" }));
    await waitFor(() => expect(writable.close).toHaveBeenCalled());
    expect(show).toHaveBeenCalledTimes(2);
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("Export_WriteFails_DiscardsTheWrite", async () => {
    const user = userEvent.setup();
    serve(view({ state: "given" }));
    const { writable } = picker();
    writable.write.mockRejectedValue(new Error("developer text"));
    exported();
    renderWithQuery(<UsageHistoryCard />);

    await user.click(await exportButton());

    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent("The copy was not made. The file you chose may be empty.");
    expect(alert).not.toHaveTextContent("developer text");
    expect(writable.abort).toHaveBeenCalled();
  });

  it("Export_DownloadFails_MentionsNoChosenFile", async () => {
    const user = userEvent.setup();
    serve(view({ state: "given" }));
    vi.spyOn(usageHistoryApi, "exportCopy").mockRejectedValue(
      new ApiError("Cannot reach it.", null, "Cannot reach it.", null, null, true),
    );
    renderWithQuery(<UsageHistoryCard />);

    await user.click(await exportButton());

    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent("The copy was not made. Cannot reach it.");
    expect(alert).not.toHaveTextContent("may be empty");
    expect(saveBlob).not.toHaveBeenCalled();
  });
});

const START_KEY = "Start a new project key";
const KEY_STARTED = "A new project key is started.";

const keyUsage = (projectKey: UsageHistory["projectKey"], reason: string | null): Partial<UsageHistory> => ({
  projectKey,
  actions: { clear: { available: true, reason: null }, newProjectKey: { available: reason === null, reason } },
});
const keyRow = async () => (await card()).findByRole("group", { name: "Project key" });

describe("UsageHistoryCard, project key", () => {
  it("ProjectKey_Missing_OffersANewKeyAndSaysWhatItDoes", async () => {
    serve(view({ state: "given" }), keyUsage("missing", null));
    renderWithQuery(<UsageHistoryCard />);

    const start = within(await keyRow()).getByRole("button", { name: START_KEY });

    expect(start).toHaveAccessibleDescription(expect.stringContaining("A new key deletes nothing."));
  });

  it.each([
    ["present", "project-key-present", "There is already a project key."],
    ["unreadable", "project-key-unreadable", "The project key cannot be read, so no new key is started."],
    ["missing", "history-not-recording", "Usage history is not being recorded, so no project key can be started."],
    ["missing", "clear-not-finished", "The Clear is not finished."],
    ["missing", "clear-time-unreadable", "The time of the last Clear cannot be read, so no new key is started."],
  ] as const)("ProjectKey_%s_%s_SaysTheReasonInThePlaceOfTheButton", async (projectKey, reason, words) => {
    serve(view({ state: "given" }), keyUsage(projectKey, reason));
    renderWithQuery(<UsageHistoryCard />);

    expect(await keyRow()).toHaveTextContent(words);
    expect(screen.queryByRole("button", { name: START_KEY })).not.toBeInTheDocument();
  });

  it("ProjectKey_MissingWhilePaused_SaysTheNoticeInThePlaceOfTheButton", async () => {
    serve(view({ state: "given" }, {}, paused()), keyUsage("missing", "history-not-recording"));
    renderWithQuery(<UsageHistoryCard />);

    expect(await keyRow()).toHaveTextContent(NOT_WHILE_PAUSED);
    expect(await timesShown(NOT_WHILE_PAUSED)).toBe(1);
    expect(screen.queryByRole("button", { name: START_KEY })).not.toBeInTheDocument();
    expect(screen.queryByText(/is not being recorded/)).not.toBeInTheDocument();
  });

  it("ProjectKey_Started_ReadsAgainAndKeepsTheFocusOnTheCard", async () => {
    const user = userEvent.setup();
    serve(view({ state: "given" }), keyUsage("missing", null));
    const start = vi.spyOn(usageHistoryApi, "startNewProjectKey").mockImplementation(async () => {
      vi.mocked(usageHistoryApi.get).mockResolvedValue(makeUsageHistory());
    });
    renderWithQuery(<UsageHistoryCard />);

    await user.click(within(await keyRow()).getByRole("button", { name: START_KEY }));

    await waitFor(() => expect(showToast).toHaveBeenCalledWith("success", KEY_STARTED));
    const present = await screen.findByText("There is already a project key.");
    await waitFor(() => expect(present).toHaveFocus());
    expect(start).toHaveBeenCalledOnce();
  });

  it.each([
    ["project-key-failed", "No project key was started, because a file could not be written.", true],
    ["folder-not-restricted", "could not be limited to your account.", true],
    ["clear-time-unreadable", "The time of the last Clear cannot be read", false],
  ])("ProjectKey_Refused_%s_SaysWhy", async (code, words, retry) => {
    const user = userEvent.setup();
    serve(view({ state: "given" }), keyUsage("missing", null));
    vi.spyOn(usageHistoryApi, "startNewProjectKey").mockRejectedValue(refusal(code));
    renderWithQuery(<UsageHistoryCard />);

    await user.click(within(await keyRow()).getByRole("button", { name: START_KEY }));

    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent(words);
    expect(within(alert).queryByRole("button", { name: "Try again" }) !== null).toBe(retry);
    expect(showToast).not.toHaveBeenCalled();
  });
});

describe("UsageHistoryCard, what a switch and a removal say", () => {
  const DELETES_HISTORY = "Switching off deletes the stored history, after a confirmation.";
  const DELETES_NAMES = "Switching off deletes the stored names, after a confirmation.";
  const SHOWS_TEXT = "Switching on shows the text to read first.";
  const NOT_REACHED = "It does not delete copies you saved or backups.";

  it("Row_Off_DoesNotSayThatSwitchingOffDeletes", async () => {
    serve(view());
    renderWithQuery(<UsageHistoryCard />);

    for (const name of [HISTORY, NAMES]) {
      expect(await toggle(name)).toHaveAccessibleDescription(expect.stringContaining(SHOWS_TEXT));
    }
    expect(screen.queryByText(/Switching off deletes/)).not.toBeInTheDocument();
  });

  it("Row_On_SaysThatSwitchingOffDeletes", async () => {
    serve(view({ state: "given" }, { state: "given" }));
    renderWithQuery(<UsageHistoryCard />);

    expect(await toggle(HISTORY)).toHaveAccessibleDescription(expect.stringContaining(DELETES_HISTORY));
    expect(await toggle(NAMES)).toHaveAccessibleDescription(expect.stringContaining(DELETES_NAMES));
    expect(screen.queryByText(/Switching on shows/)).not.toBeInTheDocument();
  });

  it.each([
    [40, "They are kept until you delete them."],
    [1, "It is kept until you delete it."],
    [null, "They are kept until you delete them."],
  ])("HeldNames_%s_SaysUntilWhen", async (nameRows, until) => {
    serve(view({ state: "given" }, { state: "declined" }), {
      summary: { months: 1, earliestDay: null, rows: 5, bytes: 10, namesHeld: true, nameRows },
    });
    renderWithQuery(<UsageHistoryCard />);

    expect(await toggle(NAMES)).toHaveAccessibleDescription(expect.stringContaining(until));
  });

  it.each([HISTORY, NAMES])("Off_%s_SaysThatCopiesAndBackupsStay", async (name) => {
    const user = userEvent.setup();
    serve(view({ state: "given" }, { state: "given" }));
    renderWithQuery(<UsageHistoryCard />);

    await user.click(await toggle(name));

    expect(screen.getByText(NOT_REACHED)).toBeInTheDocument();
    expect(button("Yes, delete")).toHaveAccessibleDescription(expect.stringContaining(NOT_REACHED));
  });
});

describe("UsageHistoryCard, the Clear row", () => {
  it("ClearRow_SaysThatNamesGoToo", async () => {
    serve(view({ state: "given" }));
    renderWithQuery(<UsageHistoryCard />);

    expect(
      await screen.findByText("Deletes the stored history and names. Your permission stays as it is."),
    ).toBeInTheDocument();
  });
});

describe("UsageHistoryCard, earlier permission after a new text", () => {
  const HISTORY_EARLIER = "A made-up earlier-permission message about history.";
  const NAMES_EARLIER = "A made-up earlier-permission message about names.";
  const earlier: Partial<UsageHistoryConsent["ownSessions"]> = {
    notices: [
      { id: "history-earlier-permission", text: HISTORY_EARLIER },
      { id: "names-earlier-permission", text: NAMES_EARLIER },
    ],
  };

  it.each(["new-text-pending", "new-text-declined"] as const)(
    "EarlierPermission_%s_StandsInTheRowOfItsKindAndNowhereElse",
    async (state) => {
      serve(view({ state }, { state }, earlier), nothingHeld);
      renderWithQuery(<UsageHistoryCard />);

      const history = await toggle(HISTORY);
      const names = await toggle(NAMES);

      expect(history).toHaveAccessibleDescription(expect.stringContaining(HISTORY_EARLIER));
      expect(history).not.toHaveAccessibleDescription(expect.stringContaining(NAMES_EARLIER));
      expect(names).toHaveAccessibleDescription(expect.stringContaining(NAMES_EARLIER));
      expect(names).not.toHaveAccessibleDescription(expect.stringContaining(HISTORY_EARLIER));
      expect(screen.queryByRole("note")).not.toBeInTheDocument();
      expect(button(WITHDRAW)).toBeInTheDocument();
    },
  );

  it.each(["new-text-pending", "new-text-declined"] as const)(
    "DeleteNames_%sWithNoStoredNames_WithdrawsThePermissionForNames",
    async (state) => {
      const user = userEvent.setup();
      serve(view({ state: "given" }, { state }, earlier), nothingHeld);
      const put = answered();
      renderWithQuery(<UsageHistoryCard />);
      await toggle(NAMES);

      await user.click(button("Delete names"));
      await user.click(button("Yes, delete"));

      await waitFor(() =>
        expect(put).toHaveBeenCalledExactlyOnceWith({ kind: "agent-names", action: "withdraw", surface: "settings" }),
      );
    },
  );
});
