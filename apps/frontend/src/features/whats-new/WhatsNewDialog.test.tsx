import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import { renderApp } from "@/common/testSetup/renderHelpers";
import { appUpdateApi } from "@/features/app-update/api";
import { sessionsApi } from "@/features/sessions/api/sessionsApi";
import { settingsApi } from "@/features/settings/api/settingsApi";
import { loadChangelog } from "./loadChangelog";
import { parseReleases, summarise } from "./parseChangelog";

vi.mock("@/features/sessions/api/sessionsApi", () => ({ sessionsApi: { list: vi.fn(), get: vi.fn() } }));
vi.mock("@/features/settings/api/settingsApi", () => ({ settingsApi: { get: vi.fn() } }));
vi.mock("./loadChangelog", () => ({ loadChangelog: vi.fn() }));

const KEY = "si-whats-new-seen";
const head = (v: string) => `## [${v}](https://example.test/compare) (2026-01-01)`;
const CHANGELOG = [
  "# Changelog",
  head("1.9.0"),
  "### Features",
  "* **ui:** a new thing ([#1](https://example.test/1))",
  "* another thing ([#2](https://example.test/2))",
  "### Bug Fixes",
  "* repair a thing ([#3](https://example.test/3))",
  head("1.8.4"),
  "### Dependencies",
  "* bump x ([#4](https://example.test/4))",
].join("\n");
const DEPS_ONLY = [head("1.9.0"), "### Dependencies", "* bump x ([#4](https://example.test/4))", "* bump y ([#5](u))"]
  .concat(head("1.8.4"), "### Features", "* old")
  .join("\n");

const useChangelog = (markdown: string) =>
  vi.mocked(loadChangelog).mockImplementation(async () => ({ releases: parseReleases(markdown), summarise }));

const stored = () => window.localStorage.getItem(KEY);
const dialog = () => screen.findByRole("dialog", { name: "New in this version" });
const queryDialog = () => screen.queryByRole("dialog", { name: "New in this version" });
const app = async (path = "/sessions") => {
  const view = renderApp(path);
  await screen.findByRole("navigation", { name: "Main navigation" });
  return view;
};

const wait = (ms = 30) =>
  act(async () => {
    await new Promise((resolve) => setTimeout(resolve, ms));
  });

// Several waits in a row, each allowed asyncUtilTimeout (5 s), must not share a 5 s test limit (issue #667).
const PAGE_CHANGE_TEST_TIMEOUT_MS = 10_000;

// The Changelog page is a lazy route and its first load brings in the Markdown renderer, which takes seconds on a loaded
// machine (issue #667). Load it here, so no test pays for it inside its own time limit. The default limit of a hook (10 s)
// was too short for it once (issue #785).
const FIRST_LOAD_TIMEOUT_MS = 60_000;
beforeAll(async () => {
  await import("@/pages/ChangelogPage");
}, FIRST_LOAD_TIMEOUT_MS);

beforeEach(() => {
  window.localStorage.clear();
  window.localStorage.setItem(KEY, "1.8.4");
  vi.mocked(settingsApi.get).mockResolvedValue({
    terminal: "cmd",
    terminals: [],
    notifications: { enabled: false, windowsState: "unknown" },
  });
  vi.mocked(sessionsApi.list).mockResolvedValue({ items: [], page: 1, pageSize: 25, totalCount: 0, totalPages: 1 });
  vi.spyOn(appUpdateApi, "version").mockResolvedValue("1.9.0");
  vi.mocked(loadChangelog).mockReset();
  useChangelog(CHANGELOG);
});
afterEach(() => vi.restoreAllMocks());

describe("WhatsNewDialog", () => {
  it("opens once with the summary, records the version as it opens, and names itself", async () => {
    await app();
    const found = await dialog();
    expect(stored()).toBe("1.9.0");
    expect(within(found).getByRole("heading", { name: "New in this version" })).toBeInTheDocument();
    expect(found).toHaveAccessibleDescription("Session Insights was updated to v1.9.0. Here is what changed.");
    expect(within(within(found).getByRole("list", { name: "Features" })).getAllByRole("listitem")).toHaveLength(2);
    expect(within(found).getByText("A new thing")).toBeInTheDocument();
    expect(within(found).getByRole("list", { name: "Bug fixes" })).toBeInTheDocument();
    expect(within(found).getByRole("link", { name: "Open the changelog" })).toHaveAttribute("href", "/changelog");
    expect(within(found).getByRole("button", { name: "Close" })).toBeInTheDocument();
  });

  it("sets no font size of its own on the body text, so it follows the density's body size", async () => {
    // jsdom has no stylesheet, so the class is what can be checked: text-sm would pin 14 px in compact density too.
    await app();
    const body = (await dialog()).querySelector("ul")?.parentElement;
    expect(body).not.toBeNull();
    expect(body?.className).not.toMatch(/\btext-(xs|sm|base|lg)\b/);
  });

  it("shows the counts line and, for a dependency-only release, one short line", async () => {
    useChangelog(DEPS_ONLY);
    await app();
    const found = await dialog();
    expect(within(found).getByText("This version updates dependencies only.")).toBeInTheDocument();
    expect(within(found).queryByRole("list")).toBeNull();
  });

  it("does not open when the version was already shown", async () => {
    window.localStorage.setItem(KEY, "1.9.0");
    await app();
    await wait();
    expect(queryDialog()).toBeNull();
  });

  it("closes with Escape, hands focus to the main content, and does not come back", async () => {
    const user = userEvent.setup();
    await app();
    await dialog();
    await user.keyboard("{Escape}");
    await waitFor(() => expect(queryDialog()).toBeNull());
    await waitFor(() => expect(document.getElementById("main-content")).toHaveFocus());
    await wait();
    expect(queryDialog()).toBeNull();
  });

  it("closes with the Close button", async () => {
    const user = userEvent.setup();
    await app();
    await user.click(within(await dialog()).getByRole("button", { name: "Close" }));
    await waitFor(() => expect(queryDialog()).toBeNull());
  });

  it(
    "opens the Changelog page from its link and closes",
    async () => {
      const user = userEvent.setup();
      await app();
      await user.click(within(await dialog()).getByRole("link", { name: "Open the changelog" }));
      await screen.findByRole("heading", { name: "Changelog", level: 1 });
      await waitFor(() => expect(queryDialog()).toBeNull());
    },
    PAGE_CHANGE_TEST_TIMEOUT_MS,
  );

  it("does not let the command palette open on top of it", async () => {
    const user = userEvent.setup();
    await app();
    await dialog();
    await user.keyboard("{Control>}k{/Control}");
    await wait();
    expect(screen.queryByRole("dialog", { name: "Command palette" })).toBeNull();
    expect(screen.getAllByRole("dialog")).toHaveLength(1);
  });

  it("never opens on the Changelog page, and records the version as seen", async () => {
    await app("/changelog");
    await wait();
    expect(queryDialog()).toBeNull();
    await waitFor(() => expect(stored()).toBe("1.9.0"));
  });

  it("stays closed, without writing, when it cannot record the version", async () => {
    vi.spyOn(Storage.prototype, "setItem").mockImplementation(() => {
      throw new DOMException("full", "QuotaExceededError");
    });
    await app();
    await wait(60);
    expect(queryDialog()).toBeNull();
    expect(stored()).toBe("1.8.4");
  });

  it("stays closed when storage cannot be read", async () => {
    vi.spyOn(Storage.prototype, "getItem").mockImplementation(() => {
      throw new DOMException("denied", "SecurityError");
    });
    await app();
    await wait(60);
    expect(queryDialog()).toBeNull();
  });
});

describe("WhatsNewDialog waits for other dialogs", () => {
  /** Opens the palette before /version answers, so the summary is ready while the palette is open. */
  const withPaletteOpenFirst = async () => {
    let answer: (version: string) => void = () => undefined;
    vi.spyOn(appUpdateApi, "version").mockReturnValue(new Promise((resolve) => (answer = resolve)));
    const user = userEvent.setup();
    const { router } = await app();
    await user.keyboard("{Control>}k{/Control}");
    await screen.findByRole("dialog", { name: "Command palette" });
    await act(async () => answer("1.9.0"));
    await wait(60);
    return { user, router };
  };

  it("does not open over the command palette, writes nothing, and opens after it closes", async () => {
    const { user } = await withPaletteOpenFirst();
    expect(queryDialog()).toBeNull();
    expect(stored()).toBe("1.8.4");
    await user.keyboard("{Escape}");
    await dialog();
    expect(stored()).toBe("1.9.0");
  });

  it("does not open over the shortcut help, and opens after it closes", async () => {
    let answer: (version: string) => void = () => undefined;
    vi.spyOn(appUpdateApi, "version").mockReturnValue(new Promise((resolve) => (answer = resolve)));
    const user = userEvent.setup();
    await app();
    await user.keyboard("?");
    await screen.findByRole("dialog", { name: "Keyboard shortcuts" });
    await act(async () => answer("1.9.0"));
    await wait(60);
    expect(queryDialog()).toBeNull();
    expect(stored()).toBe("1.8.4");
    await user.keyboard("{Escape}");
    await dialog();
  });

  it("does not open over a dialog it does not own, and opens when that one is gone", async () => {
    let answer: (version: string) => void = () => undefined;
    vi.spyOn(appUpdateApi, "version").mockReturnValue(new Promise((resolve) => (answer = resolve)));
    await app();
    // For example the application log's entry dialog, which the layout knows nothing about.
    const other = document.createElement("div");
    other.setAttribute("role", "dialog");
    other.setAttribute("aria-label", "Log entry");
    document.body.append(other);
    await act(async () => answer("1.9.0"));
    await wait(60);
    expect(queryDialog()).toBeNull();
    expect(stored()).toBe("1.8.4");
    other.remove();
    await dialog();
    expect(stored()).toBe("1.9.0");
  });

  it("does not open while the command palette is still in the document after closing, only once it is gone", async () => {
    let answer: (version: string) => void = () => undefined;
    vi.spyOn(appUpdateApi, "version").mockReturnValue(new Promise((resolve) => (answer = resolve)));
    await app();
    // Radix keeps a closing dialog in the document until its exit animation ends.
    const fading = document.createElement("div");
    fading.setAttribute("role", "dialog");
    fading.setAttribute("data-command-palette", "");
    document.body.append(fading);
    await act(async () => answer("1.9.0"));
    await wait(60);
    expect(queryDialog()).toBeNull();
    expect(stored()).toBe("1.8.4");
    fading.remove();
    await dialog();
  });

  it("records the version and never opens when the user moves to the Changelog page while it waits", async () => {
    const { user, router } = await withPaletteOpenFirst();
    await act(async () => {
      await router.navigate({ to: "/changelog" });
    });
    await user.keyboard("{Escape}");
    await wait(60);
    expect(queryDialog()).toBeNull();
    await waitFor(() => expect(stored()).toBe("1.9.0"));
  });
});

describe("WhatsNewDialog in several tabs", () => {
  const otherTabWrote = (key: string, newValue: string | null) =>
    act(() => {
      window.dispatchEvent(new StorageEvent("storage", { key, newValue, storageArea: window.localStorage }));
    });

  const pendingBehindPalette = async () => {
    let answer: (version: string) => void = () => undefined;
    vi.spyOn(appUpdateApi, "version").mockReturnValue(new Promise((resolve) => (answer = resolve)));
    const user = userEvent.setup();
    await app();
    await user.keyboard("{Control>}k{/Control}");
    await screen.findByRole("dialog", { name: "Command palette" });
    await act(async () => answer("1.9.0"));
    await wait(60);
    return user;
  };

  it("drops a pending summary when another tab records a version, and writes nothing itself", async () => {
    const user = await pendingBehindPalette();
    const setItem = vi.spyOn(Storage.prototype, "setItem");
    await otherTabWrote(KEY, "1.9.0");
    expect(setItem).not.toHaveBeenCalled();
    await user.keyboard("{Escape}");
    await wait(60);
    expect(queryDialog()).toBeNull();
    expect(stored()).toBe("1.8.4");
  });

  it.each([
    ["another key", "si-theme", "1.9.0"],
    ["an invalid value", KEY, "not-a-version"],
    ["a removed value", KEY, null],
  ])("changes nothing for %s", async (_name, key, value) => {
    const user = await pendingBehindPalette();
    await otherTabWrote(key, value);
    await user.keyboard("{Escape}");
    await dialog();
  });

  it("never opens, and writes nothing, when another tab recorded the version while the changelog loaded", async () => {
    let release: () => void = () => undefined;
    const gate = new Promise<void>((resolve) => (release = resolve));
    vi.mocked(loadChangelog).mockImplementation(async () => {
      await gate;
      return { releases: parseReleases(CHANGELOG), summarise };
    });
    await app();
    await waitFor(() => expect(loadChangelog).toHaveBeenCalled());
    window.localStorage.setItem(KEY, "1.9.0");
    const setItem = vi.spyOn(Storage.prototype, "setItem");
    await act(async () => release());
    await wait(60);
    expect(queryDialog()).toBeNull();
    expect(setItem).not.toHaveBeenCalled();
  });

  it("closes an open dialog when another tab records the version", async () => {
    await app();
    await dialog();
    await otherTabWrote(KEY, "1.9.0");
    await waitFor(() => expect(queryDialog()).toBeNull());
  });
});
