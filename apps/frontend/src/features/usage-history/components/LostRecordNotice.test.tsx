import { QueryClientProvider } from "@tanstack/react-query";
import { createMemoryHistory, createRootRoute, createRouter, RouterProvider } from "@tanstack/react-router";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import { createTestQueryClient, renderApp, renderWithQuery } from "@/common/testSetup/renderHelpers";
import { ApiError } from "@/infrastructure/api";
import { consentKey, usageHistoryApi, type UsageHistory, type UsageHistoryConsent } from "../api";
import { lostRemovalConfirmation, restoreSteps } from "../cardRules";
import { makeConsentView, makeUsageHistory } from "../testData";
import { ConsentPrompt } from "./ConsentPrompt";
import { LostRecordBanner } from "./LostRecordBanner";
import { UsageHistoryCard } from "./UsageHistoryCard";

vi.mock("@/common/toast", () => ({ showToast: vi.fn() }));

type State = UsageHistoryConsent["usageHistory"]["state"];

const HISTORY_TITLE = "There is no record of your permission for the stored usage history";
const NAMES_TITLE = "There is no record of your permission for stored names";
const BODY = "A made-up first sentence about stored data. A made-up cause. A made-up third sentence.";
const WITHOUT_RECORD = "A made-up stored-without-record notice.";
const NEWEST = "consents.unreadable-20261220T100000Z.json";
const OLDER = "consents.unreadable-20261201T100000Z.json";

const view = (
  id: "record-lost" | "names-record-lost" | null,
  history: State = "record-missing",
  ownSessions: Partial<UsageHistoryConsent["ownSessions"]> = {},
): UsageHistoryConsent => {
  const base = makeConsentView();
  const notices = id
    ? [
        { id: "stored-without-record", text: WITHOUT_RECORD },
        { id, text: BODY },
      ]
    : [];
  return {
    usageHistory: { ...base.usageHistory, state: history, asks: true },
    agentNames: { ...base.agentNames, state: "not-asked" },
    ownSessions: { ...base.ownSessions, notices, ...ownSessions },
  };
};

const serve = (consent: UsageHistoryConsent, usage: Partial<UsageHistory> = {}) => {
  vi.spyOn(usageHistoryApi, "consent").mockResolvedValue(consent);
  vi.spyOn(usageHistoryApi, "get").mockResolvedValue(
    makeUsageHistory({
      asideConsentFiles: [
        { name: OLDER, bytes: 1 },
        { name: NEWEST, bytes: 1 },
      ],
      ...usage,
    }),
  );
};

const answered = () => vi.spyOn(usageHistoryApi, "answerConsent").mockResolvedValue({ deleted: null });
const card = async () => within(await screen.findByRole("region", { name: "Usage history" }));
const notice = async () => (await card()).findByRole("note", { name: HISTORY_TITLE });
const namesNotice = async () => (await card()).findByRole("note", { name: NAMES_TITLE });
const button = (name: string) => screen.getByRole("button", { name });

afterEach(() => vi.restoreAllMocks());

describe("Lost record notice on the card", () => {
  it("Notice_HistoryLost_HasTitleBodyAndThreeChoicesAndNoMutedLine", async () => {
    serve(view("record-lost"));
    renderWithQuery(<UsageHistoryCard />);

    const shown = await notice();

    expect(shown).toHaveTextContent(BODY);
    for (const name of ["Remove stored data", "Give permission", "Restore the file"]) {
      expect(within(shown).getByRole("button", { name })).toBeEnabled();
    }
    expect(screen.queryByText(WITHOUT_RECORD)).not.toBeInTheDocument();
    expect(screen.getAllByText(BODY)).toHaveLength(1);
  });

  it("Remove_SendsNothingBeforeTheConfirmationAndNothingOnNo", async () => {
    const user = userEvent.setup();
    serve(view("record-lost"));
    const put = answered();
    renderWithQuery(<UsageHistoryCard />);
    await notice();

    await user.click(button("Remove stored data"));

    expect(
      screen.getByText(
        "This deletes all stored usage history and names: 3 months, 1,200 rows, 40 name rows, 0.3 MB. " +
          "It also deletes the project key and the consent files that were put aside, so they cannot be restored after this. " +
          "It does not delete copies you saved or backups. It cannot be undone.",
      ),
    ).toBeInTheDocument();
    await user.click(button("No"));
    expect(put).not.toHaveBeenCalled();
    expect(button("Remove stored data")).toHaveFocus();
  });

  it("Remove_Confirmed_WithdrawsUsageHistory", async () => {
    const user = userEvent.setup();
    serve(view("record-lost"));
    const put = answered();
    renderWithQuery(<UsageHistoryCard />);
    await notice();

    await user.click(button("Remove stored data"));
    await user.click(button("Yes, delete"));

    await waitFor(() =>
      expect(put).toHaveBeenCalledExactlyOnceWith({ kind: "usage-history", action: "withdraw", surface: "settings" }),
    );
  });

  const confirmRemoval = async () => {
    const user = userEvent.setup();
    await notice();
    await user.click(button("Remove stored data"));
    await user.click(button("Yes, delete"));
  };

  it("Remove_NotSaved_SaysSoAndKeepsTheNotice", async () => {
    serve(view("record-lost"));
    vi.spyOn(usageHistoryApi, "answerConsent").mockRejectedValue(
      new ApiError("made up", 409, "made up", null, "answer-not-saved"),
    );
    renderWithQuery(<UsageHistoryCard />);

    await confirmRemoval();

    expect(await (await card()).findByRole("alert")).toHaveTextContent("Your answer was not saved");
    expect(button("Try again")).toBeEnabled();
    expect(await notice()).toBeInTheDocument();
  });

  it("Remove_WithdrawalNotFinished_NamesClearAndTheNoticeGoes", async () => {
    serve(view("record-lost"));
    vi.spyOn(usageHistoryApi, "answerConsent").mockImplementation(() => {
      vi.mocked(usageHistoryApi.consent).mockResolvedValue(view(null, "withdrawn"));
      return Promise.reject(new ApiError("made up", 409, "made up", null, "withdrawal-not-finished"));
    });
    renderWithQuery(<UsageHistoryCard />);

    await confirmRemoval();

    expect(await (await card()).findByRole("alert")).toHaveTextContent(
      "Choose Clear to try again. Session Insights also tries again at its next start.",
    );
    await waitFor(() => expect(screen.queryByRole("note", { name: HISTORY_TITLE })).not.toBeInTheDocument());
  });

  it("Remove_Confirmation_StartsUnderTheButtons", async () => {
    const user = userEvent.setup();
    serve(view("record-lost"));
    renderWithQuery(<UsageHistoryCard />);
    await notice();

    await user.click(button("Remove stored data"));

    expect(button("Yes, delete").parentElement?.parentElement).toHaveAttribute("data-align", "start");
  });

  it("GiveAgain_OpensTheTextAndCancelSendsNothing", async () => {
    const user = userEvent.setup();
    serve(view("record-lost"));
    const put = answered();
    renderWithQuery(<UsageHistoryCard />);
    await notice();

    await user.click(button("Give permission"));
    const dialog = await screen.findByRole("dialog", { name: "Keep your usage history" });
    await user.click(within(dialog).getByRole("button", { name: "Cancel" }));

    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
    expect(put).not.toHaveBeenCalled();
  });

  it("GiveAgain_FolderThatCannotBeChecked_IsDisabledWithItsReason", async () => {
    serve(
      view("record-lost", "record-missing", {
        flagRaised: true,
        confirmable: false,
        raised: [{ source: "claude", kind: "not-local", reason: "Not local." }],
        notices: [
          { id: "cannot-check", text: "A made-up cannot-check notice." },
          { id: "record-lost", text: BODY },
        ],
      }),
    );
    renderWithQuery(<UsageHistoryCard />);
    const shown = await notice();

    const give = within(shown).getByRole("button", { name: "Give permission" });

    expect(give).toBeDisabled();
    expect(give).toHaveAccessibleDescription("See the warning above.");
    expect(within(shown).getByRole("button", { name: "Remove stored data" })).toBeEnabled();
  });

  it("Restore_ShowsTheStepsWithTheNewestCopy", async () => {
    const user = userEvent.setup();
    serve(view("record-lost"));
    renderWithQuery(<UsageHistoryCard />);
    await notice();
    const restore = button("Restore the file");
    expect(restore).toHaveAttribute("aria-expanded", "false");

    await user.click(restore);

    expect(restore).toHaveAttribute("aria-expanded", "true");
    expect(await notice()).toHaveTextContent(`rename ${NEWEST} to consents.json`);
    expect(screen.queryByText(new RegExp(OLDER))).not.toBeInTheDocument();
  });

  it("Notice_Names_RemovesNamesOnly", async () => {
    const user = userEvent.setup();
    serve(view("names-record-lost", "given"));
    const put = answered();
    renderWithQuery(<UsageHistoryCard />);
    await namesNotice();

    await user.click(button("Remove stored names"));
    expect(
      screen.getByText(
        "This deletes all stored names: 40 name rows. It does not delete copies you saved or backups. It cannot be undone.",
      ),
    ).toBeInTheDocument();
    await user.click(button("Yes, delete"));

    await waitFor(() =>
      expect(put).toHaveBeenCalledExactlyOnceWith({ kind: "agent-names", action: "withdraw", surface: "settings" }),
    );
  });

  it("Notice_NamesWithoutHistory_GiveIsDisabledUntilHistoryIsOn", async () => {
    serve(view("names-record-lost", "declined"));
    renderWithQuery(<UsageHistoryCard />);
    const shown = await namesNotice();

    const give = within(shown).getByRole("button", { name: "Give permission" });

    expect(give).toBeDisabled();
    expect(give).toHaveAccessibleDescription("Switch usage history on first.");
  });
});

describe("Removal confirmation", () => {
  const usage = (asides: number | null) =>
    makeUsageHistory({
      asideConsentFiles:
        asides === null ? null : Array.from({ length: asides }, (_, i) => ({ name: `${i}`, bytes: 1 })),
    });
  const START =
    "This deletes all stored usage history and names: 3 months, 1,200 rows, 40 name rows, 0.3 MB. It also deletes ";
  const END = " It does not delete copies you saved or backups. It cannot be undone.";

  it.each([
    ["none", usage(0), "record-missing", "the project key."],
    [
      "one aside",
      usage(1),
      "record-missing",
      "the project key and the consent file that was put aside, so that file cannot be restored after this.",
    ],
    [
      "an unreadable file in place",
      usage(0),
      "record-unreadable",
      "the project key and the consent file that cannot be read, so that file cannot be restored after this.",
    ],
    [
      "unreadable and aside",
      usage(2),
      "record-unreadable",
      "the project key, the consent file that cannot be read and the consent files that were put aside, so they cannot be restored after this.",
    ],
    [
      "aside not known",
      usage(null),
      "record-missing",
      "the project key and any consent file that was put aside, so such a file cannot be restored after this.",
    ],
    [
      "unreadable and aside not known",
      usage(null),
      "record-unreadable",
      "the project key, the consent file that cannot be read and any consent file that was put aside, so they cannot be restored after this.",
    ],
  ] as const)("RemovalConfirmation_%s", (_name, history, state, middle) => {
    expect(lostRemovalConfirmation("usage-history", history, state)).toBe(`${START}${middle}${END}`);
  });

  it("RemovalConfirmation_UsageReadFailed_IsConditional", () => {
    expect(lostRemovalConfirmation("usage-history", undefined, "record-missing")).toBe(
      "This deletes all stored usage history and names. It also deletes the project key and any consent file that was " +
        `put aside, so such a file cannot be restored after this.${END}`,
    );
  });
});

describe("Restore steps", () => {
  const usage = (names: string[] | null) =>
    makeUsageHistory({ asideConsentFiles: names && names.map((name) => ({ name, bytes: 1 })), dataFolder: "D:\\Data" });
  const AGAIN =
    " If the file still cannot be read, this message comes back and nothing is deleted." +
    " If the restored file records that you withdrew your permission, Session Insights then deletes that data.";
  const STILL_THERE =
    "Close Session Insights. In the folder D:\\Data, consents.json is still there. It may be a good file: another program" +
    " can hold it open, your account may not be allowed to read it, or a newer version of Session Insights may have" +
    " written it. If so, solve that and start Session Insights again. If you replace the file instead, move it to another" +
    " folder first, so that you keep it. Then ";

  it.each([
    [
      "a copy",
      usage([OLDER, NEWEST]),
      "record-missing",
      `Close Session Insights. In the folder D:\\Data, rename ${NEWEST} to consents.json, or put back your own backup under that name. Then start Session Insights again.${AGAIN}`,
    ],
    [
      "no copy",
      usage([]),
      "record-missing",
      `Close Session Insights. In the folder D:\\Data, put back your own backup of consents.json. Then start Session Insights again.${AGAIN}`,
    ],
    [
      "an unreadable file in place",
      usage([]),
      "record-unreadable",
      `${STILL_THERE}put back your own backup of consents.json and start Session Insights again.${AGAIN}`,
    ],
    [
      "an unreadable file in place and a copy",
      usage([NEWEST]),
      "record-unreadable",
      `${STILL_THERE}rename ${NEWEST} to consents.json, or put back your own backup under that name and start Session Insights again.${AGAIN}`,
    ],
    [
      "a file that is there already",
      usage([]),
      "declined",
      `Close Session Insights. In the folder D:\\Data, put back your own backup of consents.json. Then start Session Insights again.${AGAIN}` +
        " A consents.json file is there now with your later answers. Replacing it loses them.",
    ],
  ] as const)("RestoreSteps_%s", (_name, history, state, expected) => {
    expect(restoreSteps(history, state)).toBe(expected);
  });

  it("RestoreSteps_UnknownFacts_NamesTheDataFolder", () => {
    expect(restoreSteps(undefined, "record-missing")).toContain("In the data folder, put back your own backup");
  });
});

describe("Lost record and the consent question", () => {
  const renderPrompt = () => {
    const client = createTestQueryClient();
    render(
      <QueryClientProvider client={client}>
        <ConsentPrompt />
      </QueryClientProvider>,
    );
    return client;
  };

  it.each(["record-lost", "names-record-lost"] as const)("Prompt_With %s, DoesNotOpen", async (id) => {
    serve(view(id));
    const put = answered();
    const client = renderPrompt();

    await waitFor(() => expect(client.getQueryState(consentKey)?.status).toBe("success"));

    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(put).not.toHaveBeenCalled();
  });
});

describe("Lost record banner", () => {
  const renderBanner = () => {
    const client = createTestQueryClient();
    const route = createRootRoute({ component: LostRecordBanner });
    const router = createRouter({ routeTree: route, history: createMemoryHistory({ initialEntries: ["/"] }) });
    render(
      <QueryClientProvider client={client}>
        <RouterProvider router={router} />
      </QueryClientProvider>,
    );
    return client;
  };

  it.each([
    ["record-lost", HISTORY_TITLE],
    ["names-record-lost", NAMES_TITLE],
  ] as const)("Banner_%s_HasTitleWhatHappenedAndALink", async (id, title) => {
    serve(view(id));
    renderBanner();

    const shown = await screen.findByRole("status", { name: "Stored data" });

    expect(shown.textContent).toBe(`${title}A made-up first sentence about stored data. A made-up cause.Open Settings`);
    expect(within(shown).getByRole("link", { name: "Open Settings" })).toBeInTheDocument();
    expect(within(shown).queryByRole("button")).not.toBeInTheDocument();
  });

  it.each([
    ["record-cannot-open", "Your saved answers cannot be opened"],
    ["record-newer", "Your saved answers are from a newer version"],
  ])("Banner_%s_SaysTheAnswersAreKeptAndOffersNoAnswer", async (id, title) => {
    const ownSessions = { ...makeConsentView().ownSessions, notices: [{ id, text: BODY }] };
    serve(view(null, "record-unreadable", ownSessions));
    renderBanner();

    const shown = await screen.findByRole("status", { name: "Stored data" });

    expect(shown).toHaveTextContent(title);
    expect(within(shown).queryByRole("button")).not.toBeInTheDocument();
  });

  it("Banner_WithoutTheNotice_ShowsNothing", async () => {
    serve(view(null));
    const client = renderBanner();

    await waitFor(() => expect(client.getQueryState(consentKey)?.status).toBe("success"));

    expect(screen.queryByRole("status", { name: "Stored data" })).not.toBeInTheDocument();
  });
});

describe("Lost record on Home", () => {
  it("Home_HistoryLost_ShowsTheBanner", async () => {
    serve(view("record-lost"));
    renderApp("/");

    expect(await screen.findByRole("status", { name: "Stored data" })).toHaveTextContent(HISTORY_TITLE);
  });
});
