import { QueryClientProvider } from "@tanstack/react-query";
import { createMemoryHistory, createRootRoute, createRouter, RouterProvider } from "@tanstack/react-router";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import { createTestQueryClient, renderApp, renderWithQuery } from "@/common/testSetup/renderHelpers";
import { ApiError } from "@/infrastructure/api";
import { consentKey, usageHistoryApi, type UsageHistory, type UsageHistoryConsent } from "../api";
import { restoreSteps } from "../cardRules";
import { makeConsentView, makeUsageHistory } from "../testData";
import { ConsentPrompt } from "./ConsentPrompt";
import { LostRecordBanner } from "./LostRecordBanner";
import { UsageHistoryCard } from "./UsageHistoryCard";

vi.mock("@/common/toast", () => ({ showToast: vi.fn() }));

type State = UsageHistoryConsent["usageHistory"]["state"];

const HISTORY_TITLE = "The record of your permission cannot be read";
const NAMES_TITLE = "There is no record of your permission for stored names";
const BODY = "A made-up first sentence about the lost record. A made-up second sentence.";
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
    for (const name of ["Remove stored data", "Give permission again", "Restore the file"]) {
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

  it("Remove_Fails_SaysSoAndKeepsTheNotice", async () => {
    const user = userEvent.setup();
    serve(view("record-lost"));
    vi.spyOn(usageHistoryApi, "answerConsent").mockRejectedValue(
      new ApiError("made up", 409, "made up", null, "withdrawal-not-finished"),
    );
    renderWithQuery(<UsageHistoryCard />);
    await notice();

    await user.click(button("Remove stored data"));
    await user.click(button("Yes, delete"));

    expect(await (await card()).findByRole("alert")).toBeInTheDocument();
    expect(await notice()).toBeInTheDocument();
  });

  it("GiveAgain_OpensTheTextAndCancelSendsNothing", async () => {
    const user = userEvent.setup();
    serve(view("record-lost"));
    const put = answered();
    renderWithQuery(<UsageHistoryCard />);
    await notice();

    await user.click(button("Give permission again"));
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

    const give = within(shown).getByRole("button", { name: "Give permission again" });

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

    const give = within(shown).getByRole("button", { name: "Give permission again" });

    expect(give).toBeDisabled();
    expect(give).toHaveAccessibleDescription("Switch usage history on first.");
  });
});

describe("Restore steps", () => {
  const usage = (names: string[] | null) =>
    makeUsageHistory({ asideConsentFiles: names && names.map((name) => ({ name, bytes: 1 })), dataFolder: "D:\\Data" });
  const AGAIN =
    " Then start Session Insights again. If the file still cannot be read, this message comes back and nothing is deleted." +
    " If the restored file records that you withdrew your permission, Session Insights then deletes that data.";

  it.each([
    [
      "a copy",
      usage([OLDER, NEWEST]),
      "record-missing",
      `Close Session Insights. In the folder D:\\Data, rename ${NEWEST} to consents.json, or put back your own backup under that name.${AGAIN}`,
    ],
    [
      "no copy",
      usage([]),
      "record-missing",
      `Close Session Insights. In the folder D:\\Data, put back your own backup of consents.json.${AGAIN}`,
    ],
    [
      "unknown facts",
      undefined,
      "record-unreadable",
      `Close Session Insights. In the data folder, put back your own backup of consents.json.${AGAIN}`,
    ],
    [
      "a file that is there already",
      usage([]),
      "declined",
      `Close Session Insights. In the folder D:\\Data, put back your own backup of consents.json.${AGAIN}` +
        " A consents.json file is there now with your later answers. Replacing it loses them.",
    ],
  ] as const)("RestoreSteps_%s", (_name, history, state, expected) => {
    expect(restoreSteps(history, state)).toBe(expected);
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
  ] as const)("Banner_%s_HasTitleFirstSentenceAndALink", async (id, title) => {
    serve(view(id));
    renderBanner();

    const shown = await screen.findByRole("status", { name: "Stored data" });

    expect(shown.textContent).toBe(`${title}A made-up first sentence about the lost record.Open Settings`);
    expect(within(shown).getByRole("link", { name: "Open Settings" })).toBeInTheDocument();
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
