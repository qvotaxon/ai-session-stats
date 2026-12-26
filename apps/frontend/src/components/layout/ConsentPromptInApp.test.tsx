import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { AxiosError } from "axios";
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import { renderApp, renderWithQuery } from "@/common/testSetup/renderHelpers";
import { UpdateRestartContext } from "@/common/updateRestart/updateRestartContext";
import { appUpdateApi } from "@/features/app-update/api";
import { usageHistoryApi, type UsageHistoryConsent } from "@/features/usage-history/api";
import { ConsentPrompt } from "@/features/usage-history/components/ConsentPrompt";
import { makeConsentView } from "@/features/usage-history/testData";
import { loadChangelog } from "@/features/whats-new/loadChangelog";
import { parseReleases, summarise } from "@/features/whats-new/parseChangelog";
import { apiClient } from "@/infrastructure/api";

vi.mock("@/features/whats-new/loadChangelog", () => ({ loadChangelog: vi.fn() }));

const CHANGELOG = [
  "# Changelog",
  "## [1.9.0](https://example.test/compare) (2026-01-01)",
  "### Features",
  "* a new thing ([#1](https://example.test/1))",
  "## [1.8.4](https://example.test/compare) (2026-01-01)",
  "### Features",
  "* an old thing ([#2](https://example.test/2))",
].join("\n");

// The first load of a lazy page in a full parallel run can take longer than the 5 s default (issue #398).
const PRELOAD_TIMEOUT_MS = 60_000;

const HISTORY_TITLE = "Keep your usage history";
const NAMES_TITLE = "Keep the names of agents, skills and plugins";
const WHATS_NEW = "New in this version";

const view = (history: Partial<UsageHistoryConsent["usageHistory"]> = {}): UsageHistoryConsent => {
  const base = makeConsentView();
  return {
    ...base,
    usageHistory: { ...base.usageHistory, state: "not-asked", asks: true, ...history },
    agentNames: { ...base.agentNames, state: "not-asked", asks: false },
  };
};

const consent = () => vi.spyOn(usageHistoryApi, "consent");
const dialog = (name: string) => screen.findByRole("dialog", { name });
const queryDialog = (name: string) => screen.queryByRole("dialog", { name });
const button = (name: string) => screen.getByRole("button", { name });
const wait = (ms = 30) => act(() => new Promise<void>((resolve) => setTimeout(resolve, ms)));

/** A read that answers only when the test says so. */
const later = () => {
  let answer: (value: UsageHistoryConsent) => void = () => {};
  const read = consent().mockReturnValue(new Promise((resolve) => (answer = resolve)));
  return { read, answer: async (value: UsageHistoryConsent) => (answer(value), wait()) };
};

const app = async (path = "/sessions") => {
  const rendered = renderApp(path);
  await screen.findByRole("navigation", { name: "Main navigation" });
  return rendered;
};

const originalAdapter = apiClient.defaults.adapter;

beforeAll(async () => {
  await Promise.all([
    import("@/pages/DashboardPage"),
    import("@/pages/SessionsPage"),
    import("@/pages/SessionDetailPage"),
    import("@/pages/HarnessPage"),
    import("@/pages/EvolvePage"),
    import("@/pages/SettingsPage"),
    import("@/pages/ApplicationLogPage"),
    import("@/pages/ChangelogPage"),
  ]);
}, PRELOAD_TIMEOUT_MS);

beforeEach(() => {
  window.localStorage.clear();
  window.localStorage.setItem("si-whats-new-seen", "1.8.4");
  // The pages get no data: what is under test is the shell and whether a page is shown at all.
  apiClient.defaults.adapter = (config) => Promise.reject(new AxiosError("made up", "ERR_BAD_REQUEST", config));
  vi.spyOn(appUpdateApi, "version").mockResolvedValue("1.9.0");
  vi.spyOn(usageHistoryApi, "answerConsent").mockResolvedValue({ deleted: null });
  vi.mocked(loadChangelog).mockImplementation(async () => ({ releases: parseReleases(CHANGELOG), summarise }));
});
afterEach(() => {
  apiClient.defaults.adapter = originalAdapter;
  vi.restoreAllMocks();
});

describe("the consent prompt in the app", () => {
  it("ConsentPromptInApp_Asks_ComesBeforeWhatIsNew", async () => {
    consent().mockResolvedValue(view());
    await app();
    await dialog(HISTORY_TITLE);
    await wait();
    expect(queryDialog(WHATS_NEW)).not.toBeInTheDocument();

    await userEvent.click(button("Do not keep"));

    expect(await dialog(WHATS_NEW)).toBeInTheDocument();
    expect(queryDialog(HISTORY_TITLE)).not.toBeInTheDocument();
  });

  it("ConsentPromptInApp_BetweenHistoryAndNames_WhatIsNewStaysClosed", async () => {
    consent()
      .mockResolvedValueOnce(view())
      .mockResolvedValue(view({ state: "given", asks: false }));
    await app();
    await dialog(HISTORY_TITLE);

    await userEvent.click(button("Keep"));
    await dialog(NAMES_TITLE);
    await wait();
    expect(queryDialog(WHATS_NEW)).not.toBeInTheDocument();

    await userEvent.click(button("Do not keep"));
    expect(await dialog(WHATS_NEW)).toBeInTheDocument();
  });

  it("ConsentPromptInApp_WhileTheViewLoads_WhatIsNewWaits", async () => {
    const pending = later();
    await app();
    await waitFor(() => expect(loadChangelog).toHaveBeenCalled());
    await wait();
    expect(queryDialog(WHATS_NEW)).not.toBeInTheDocument();

    await pending.answer(view({ state: "declined", asks: false }));

    expect(await dialog(WHATS_NEW)).toBeInTheDocument();
  });

  it("ConsentPromptInApp_ViewCannotBeRead_WhatIsNewStillOpens", async () => {
    consent().mockRejectedValue(new Error("made up"));
    await app();

    expect(await dialog(WHATS_NEW)).toBeInTheDocument();
    expect(queryDialog(HISTORY_TITLE)).not.toBeInTheDocument();
  });

  it.each([
    ["the command palette", "{Control>}k{/Control}", "Command palette"],
    ["the shortcut help", "?", "Keyboard shortcuts"],
  ])("ConsentPromptInApp_Over %s, WaitsUntilItIsClosed", async (_name, keys, title) => {
    const pending = later();
    await app();
    await userEvent.keyboard(keys);
    await dialog(title);

    await pending.answer(view());
    expect(queryDialog(HISTORY_TITLE)).not.toBeInTheDocument();
    await userEvent.keyboard("{Escape}");

    expect(await dialog(HISTORY_TITLE)).toBeInTheDocument();
    expect(screen.getAllByRole("dialog")).toHaveLength(1);
  });

  it("ConsentPromptInApp_OverADialogOfAPage_WaitsUntilItIsGone", async () => {
    const pending = later();
    await app();
    const other = document.createElement("div");
    other.setAttribute("role", "alertdialog");
    document.body.append(other);

    await pending.answer(view());
    expect(queryDialog(HISTORY_TITLE)).not.toBeInTheDocument();
    other.remove();

    expect(await dialog(HISTORY_TITLE)).toBeInTheDocument();
  });

  it("ConsentPromptInApp_DuringAnUpdateRestart_Waits", async () => {
    const read = consent().mockResolvedValue(view());
    const restart = (waiting: boolean) => (
      <UpdateRestartContext.Provider value={{ waiting, setWaiting: () => {} }}>
        <ConsentPrompt />
      </UpdateRestartContext.Provider>
    );
    const { unmount } = renderWithQuery(restart(true));
    await waitFor(() => expect(read).toHaveBeenCalled());
    await wait();
    expect(queryDialog(HISTORY_TITLE)).not.toBeInTheDocument();

    unmount();
    renderWithQuery(restart(false));
    expect(await dialog(HISTORY_TITLE)).toBeInTheDocument();
  });

  it("ConsentPrompt_BlockedAfterItOpened_StaysOpen", async () => {
    consent().mockResolvedValue(view());
    renderWithQuery(<ConsentPrompt />);
    await dialog(HISTORY_TITLE);
    const other = document.createElement("div");
    other.setAttribute("role", "dialog");

    document.body.append(other);
    await wait();

    expect(queryDialog(HISTORY_TITLE)).toBeInTheDocument();
    other.remove();
  });
});

describe("a text opened from the Settings card", () => {
  it("ConsentPromptInApp_KeepFromTheCard_AsksNothingMore", async () => {
    const user = userEvent.setup();
    const closed = view({ state: "declined", asks: false });
    const read = consent().mockResolvedValue(closed);
    // With history now given, the server reports the names question as due.
    vi.mocked(usageHistoryApi.answerConsent).mockImplementation(async () => {
      read.mockResolvedValue({
        ...closed,
        usageHistory: { ...closed.usageHistory, state: "given" },
        agentNames: { ...closed.agentNames, state: "not-asked", asks: true },
      });
      return { deleted: null };
    });
    // Nothing else may open over the page.
    window.localStorage.setItem("si-whats-new-seen", "1.9.0");
    await app("/settings");

    await user.click(await screen.findByRole("switch", { name: "Keep usage history" }));
    await user.click(await screen.findByRole("button", { name: "Keep" }));

    await waitFor(() => expect(screen.getByRole("switch", { name: "Keep usage history" })).toBeChecked());
    await wait(100);
    expect(queryDialog(NAMES_TITLE)).not.toBeInTheDocument();
  });
});

describe("every page with usage history not given (GDPR Art. 7(4))", () => {
  const PAGES = [
    ["/", "Home"],
    ["/sessions", "Sessions"],
    ["/sessions/00000000-0000-0000-0000-000000000000", "Sessions"],
    ["/harness", "MSDC harness"],
    ["/evolve", "Evolve"],
    ["/settings", "Settings"],
    ["/application-log", "Application log"],
    ["/changelog", "Changelog"],
  ];

  it.each(PAGES)("shows %s without a question in the way", async (path, heading) => {
    consent().mockResolvedValue(view({ state: "declined", asks: false }));
    window.localStorage.setItem("si-whats-new-seen", "1.9.0");
    await app(path);

    const main = screen.getByRole("main");
    expect(await within(main).findByRole("heading", { level: 1, name: heading })).toBeInTheDocument();
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });
});
