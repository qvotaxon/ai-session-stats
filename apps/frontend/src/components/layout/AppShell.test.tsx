import { act, fireEvent, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import { makeSummary } from "@/common/testSetup/fixtures";
import { renderApp as renderRoute } from "@/common/testSetup/renderHelpers";
import { showToast } from "@/common/toast";
import { sessionsApi } from "@/features/sessions/api/sessionsApi";
import { settingsApi } from "@/features/settings/api/settingsApi";

vi.mock("@/features/sessions/api/sessionsApi", () => ({ sessionsApi: { list: vi.fn(), get: vi.fn() } }));
vi.mock("@/common/toast", () => ({ showToast: vi.fn() }));
vi.mock("@/features/settings/api/settingsApi", () => ({ settingsApi: { get: vi.fn() } }));
vi.mock("../../../../../CHANGELOG.md?raw", () => ({ default: "# Changelog\n\n## [1.0.0] (2026-01-01)\n" }));

const list = vi.mocked(sessionsApi.list);
const SESSIONS = [
  makeSummary({ id: "a", title: "Alpha session" }),
  makeSummary({ id: "b", title: "Beta session", source: "claude" }),
];

/** Renders the app and waits until the router has put the shell on screen. */
const renderApp = async (path: string) => {
  const view = renderRoute(path);
  await screen.findByRole("navigation", { name: "Main navigation" });
  return view;
};

const nav = () => screen.getByRole("navigation", { name: "Main navigation" });

const openPalette = async (user: ReturnType<typeof userEvent.setup>) => {
  await user.keyboard("{Control>}k{/Control}");
  return screen.findByRole("dialog", { name: "Command palette" });
};

// The shell renders every route lazily; load the page modules once so a cold dynamic import is not
// charged to the timeout of the first test that navigates (issue #398).
const PRELOAD_TIMEOUT_MS = 60_000;

describe("app shell", () => {
  beforeAll(async () => {
    await Promise.all([
      import("../../pages/DashboardPage"),
      import("../../pages/SessionsPage"),
      import("../../pages/HarnessPage"),
      import("../../pages/EvolvePage"),
      import("../../pages/SessionDetailPage"),
      import("../../pages/SettingsPage"),
      import("../../pages/ApplicationLogPage"),
      import("../../pages/ChangelogPage"),
    ]);
  }, PRELOAD_TIMEOUT_MS);

  beforeEach(() => {
    window.localStorage.clear();
    document.documentElement.classList.remove("dark");
    document.documentElement.removeAttribute("data-density");
    vi.mocked(settingsApi.get).mockResolvedValue({
      terminal: "cmd",
      terminals: [],
      notifications: { enabled: false, windowsState: "unknown" },
    });
    list.mockReset();
    list.mockImplementation((query) =>
      Promise.resolve({
        items: SESSIONS.filter((session) => session.title.toLowerCase().includes((query.search ?? "").toLowerCase())),
        page: query.page,
        pageSize: query.pageSize,
        totalCount: 2,
        totalPages: 1,
      }),
    );
  });

  describe("sidebar", () => {
    it("groups today's pages and links nothing that does not exist", async () => {
      await renderApp("/changelog");

      const you = within(nav()).getByRole("group", { name: "You" });
      expect(
        within(you)
          .getAllByRole("link")
          .map((link) => link.textContent),
      ).toEqual([
        expect.stringContaining("Home"),
        expect.stringContaining("Sessions"),
        expect.stringContaining("Trends"),
        expect.stringContaining("Evolve"),
      ]);
      expect(within(you).getByRole("link", { name: /Home/ })).toHaveAttribute("href", "/");
      expect(within(you).getByRole("link", { name: /Evolve/ })).toHaveAttribute("href", "/evolve");
      const harness = within(nav()).getByRole("group", { name: "Harness" });
      expect(within(harness).getByRole("link", { name: "Harness" })).toHaveAttribute("href", "/harness");
      expect(
        within(screen.getByRole("navigation", { name: "System" })).getByRole("link", { name: /Settings/ }),
      ).toHaveAttribute("href", "/settings");
      expect(within(screen.getByRole("complementary")).queryByRole("link", { name: /Changelog|log/i })).toBeNull();
    });

    it("marks the active item and keeps Settings highlighted on its child pages", async () => {
      await renderApp("/changelog");
      await screen.findByRole("heading", { name: "Changelog", level: 1 });

      const settings = within(screen.getByRole("navigation", { name: "System" })).getByRole("link", {
        name: /Settings/,
      });
      expect(settings).toHaveAttribute("aria-current", "page");
      expect(within(nav()).queryAllByRole("link", { current: "page" })).toHaveLength(0);

      const breadcrumb = screen.getByRole("navigation", { name: "Breadcrumb" });
      expect(within(breadcrumb).getByRole("link", { name: "Settings" })).toHaveAttribute("href", "/settings");
      expect(within(breadcrumb).getByText("Changelog")).toHaveAttribute("aria-current", "page");
    });

    it("lets the breadcrumb link draw its focus ring: nothing around it clips, only its text truncates", async () => {
      await renderApp("/changelog");
      const link = within(screen.getByRole("navigation", { name: "Breadcrumb" })).getByRole("link", {
        name: "Settings",
      });

      // The ring sits 2 px outside the link, so an ancestor with overflow other than visible would cut it off.
      const clipping = /(^|\s)(truncate|overflow-(hidden|clip|auto|scroll|x-\w+|y-\w+))(\s|$)/;
      for (let element = link.parentElement; element && element.tagName !== "HEADER"; element = element.parentElement)
        expect(element.className, element.tagName).not.toMatch(clipping);
      expect(link).toHaveClass("truncate");
    });

    it("collapses to icons with accessible names, and remembers the state", async () => {
      const user = userEvent.setup();
      const { unmount } = await renderApp("/changelog");
      expect(within(nav()).getByText("Evolve")).toBeVisible();

      await user.click(screen.getByRole("button", { name: "Collapse sidebar" }));
      expect(window.localStorage.getItem("si-sidebar")).toBe("collapsed");
      expect(within(nav()).queryByText("Evolve")).toBeNull();
      expect(within(nav()).getByRole("link", { name: "Evolve" })).toBeInTheDocument();

      unmount();
      await renderApp("/changelog");
      expect(screen.getByRole("button", { name: "Expand sidebar" })).toBeInTheDocument();
    });
  });

  it("slides the pill to the active item, and turns the slide off under reduced motion", async () => {
    const user = userEvent.setup();
    await renderApp("/changelog");
    const pill = screen.getByTestId("nav-pill");
    expect(pill).toHaveAttribute("data-active-id", "settings");
    expect(pill).toHaveClass("transition-[transform,height,opacity]", "motion-reduce:transition-none");

    await user.keyboard("gs");
    await waitFor(() => expect(pill).toHaveAttribute("data-active-id", "sessions"));
    expect(pill.style.transform).toMatch(/^translateY\(/);
  });

  it("slides on a route change: the observer's first callback must not cancel the slide", async () => {
    vi.stubGlobal(
      "ResizeObserver",
      class {
        callback: () => void;
        constructor(callback: () => void) {
          this.callback = callback;
        }
        observe() {
          queueMicrotask(this.callback);
        }
        unobserve() {}
        disconnect() {}
      },
    );
    try {
      const user = userEvent.setup();
      await renderApp("/changelog");
      const pill = screen.getByTestId("nav-pill");
      // jsdom measures every link at 0, which hides the difference between the starting and the destination item.
      // Give the destination (Sessions) a position of its own, as in a real layout.
      const sessionsLink = within(nav()).getByRole("link", { name: /Sessions/ });
      vi.spyOn(sessionsLink, "getBoundingClientRect").mockReturnValue({ top: 120 } as DOMRect);
      Object.defineProperty(sessionsLink, "offsetHeight", { configurable: true, value: 30 });
      // Record every write to the pill's transition.
      const descriptor = Object.getOwnPropertyDescriptor(Object.getPrototypeOf(pill.style), "transition");
      const writes: string[] = [];
      Object.defineProperty(pill.style, "transition", {
        configurable: true,
        get: () => descriptor?.get?.call(pill.style) as string,
        set: (value: string) => {
          writes.push(value);
          descriptor?.set?.call(pill.style, value);
        },
      });

      await user.keyboard("gs");
      await waitFor(() => expect(pill).toHaveAttribute("data-active-id", "sessions"));
      await act(async () => {
        await Promise.resolve();
      });

      expect(writes).not.toContain("none");
      expect(pill.style.transform).toBe("translateY(120px)");
      expect(pill.style.height).toBe("30px");
    } finally {
      vi.unstubAllGlobals();
    }
  });

  it("moves the pill without sliding when the layout changes under it", async () => {
    const callbacks: Array<() => void> = [];
    vi.stubGlobal(
      "ResizeObserver",
      class {
        callback: () => void;
        constructor(callback: () => void) {
          this.callback = callback;
          callbacks.push(callback);
        }
        observe() {
          // Browsers deliver one initial callback for a newly observed element.
          queueMicrotask(this.callback);
        }
        unobserve() {}
        disconnect() {}
      },
    );
    try {
      await renderApp("/changelog");
      const pill = screen.getByTestId("nav-pill");
      const settings = within(screen.getByRole("navigation", { name: "System" })).getByRole("link", {
        name: /Settings/,
      });
      expect(callbacks.length).toBeGreaterThan(0);

      // The pinned system block moves, for example when the window height changes.
      vi.spyOn(settings, "getBoundingClientRect").mockReturnValue({ top: 240 } as DOMRect);
      act(() => callbacks.forEach((callback) => callback()));
      expect(pill.style.transform).toBe("translateY(240px)");
      expect(pill.style.transition).toBe("");

      // The main navigation scrolling re-measures too.
      vi.spyOn(settings, "getBoundingClientRect").mockReturnValue({ top: 180 } as DOMRect);
      fireEvent.scroll(screen.getByRole("navigation", { name: "Main navigation" }));
      expect(pill.style.transform).toBe("translateY(180px)");
    } finally {
      vi.unstubAllGlobals();
    }
  });

  describe("below 900 px", () => {
    const narrowViewport = () =>
      vi.spyOn(window, "matchMedia").mockImplementation(
        (query) =>
          ({
            matches: query.includes("899"),
            media: query,
            addEventListener: () => undefined,
            removeEventListener: () => undefined,
          }) as unknown as MediaQueryList,
      );

    it("forces icons and offers no collapse control, key or action, so the stored choice is not rewritten", async () => {
      const matchMedia = narrowViewport();
      const user = userEvent.setup();
      await renderApp("/changelog");

      expect(within(nav()).queryByText("Evolve")).toBeNull();
      expect(screen.queryByRole("button", { name: /sidebar/i })).toBeNull();
      await user.keyboard("[[");
      expect(window.localStorage.getItem("si-sidebar")).toBeNull();

      const dialog = await openPalette(user);
      expect(within(dialog).queryByRole("option", { name: /sidebar/i })).toBeNull();
      matchMedia.mockRestore();
    });
  });

  describe("top bar", () => {
    it("holds the search, theme, density and shortcut help controls", async () => {
      await renderApp("/changelog");
      expect(screen.getByRole("button", { name: "Search and commands" })).toBeInTheDocument();
      expect(screen.getByRole("button", { name: "Change theme" })).toBeInTheDocument();
      expect(screen.getByRole("button", { name: "Change density" })).toBeInTheDocument();
      expect(screen.getByRole("button", { name: "Keyboard shortcuts" })).toBeInTheDocument();
    });

    it("keeps only list items inside the breadcrumb list", async () => {
      await renderApp("/changelog");
      const list = within(screen.getByRole("navigation", { name: "Breadcrumb" })).getByRole("list");
      expect(Array.from(list.children).map((child) => child.tagName)).toEqual(["LI", "LI"]);
    });

    it("applies the stored density and changes it from the density menu", async () => {
      const user = userEvent.setup();
      await renderApp("/changelog");
      await waitFor(() => expect(document.documentElement.dataset.density).toBe("compact"));

      await user.click(screen.getByRole("button", { name: "Change density" }));
      await user.click(await screen.findByRole("menuitemradio", { name: "Comfortable" }));

      expect(document.documentElement.dataset.density).toBe("comfortable");
      expect(window.localStorage.getItem("si-density")).toBe("comfortable");
    });
  });

  describe("command palette", () => {
    it("opens with Ctrl+K and offers pages, recent sessions and actions when the query is empty", async () => {
      const user = userEvent.setup();
      await renderApp("/changelog");
      const dialog = await openPalette(user);

      expect(within(dialog).getByRole("combobox")).toHaveFocus();
      const pages = within(dialog).getByRole("group", { name: "Pages" });
      expect(within(pages).getByRole("option", { name: /Home/ })).toBeInTheDocument();
      expect(within(pages).getByRole("option", { name: /Application log/ })).toBeInTheDocument();
      const recent = await within(dialog).findByRole("group", { name: "Recent sessions" });
      expect(within(recent).getByRole("option", { name: /Alpha session/ })).toBeInTheDocument();
      expect(within(dialog).getByRole("group", { name: "Actions" })).toBeInTheDocument();
    });

    it("moves with the arrow keys, runs with Enter and closes with Esc", async () => {
      const user = userEvent.setup();
      const { router } = await renderApp("/changelog");
      let dialog = await openPalette(user);
      const input = within(dialog).getByRole("combobox");

      expect(within(dialog).getAllByRole("option")[0]).toHaveAttribute("aria-selected", "true");
      await user.keyboard("{ArrowDown}");
      expect(within(dialog).getAllByRole("option")[1]).toHaveAttribute("aria-selected", "true");
      expect(input).toHaveAttribute("aria-activedescendant", within(dialog).getAllByRole("option")[1].id);
      await user.keyboard("{ArrowUp}");
      expect(within(dialog).getAllByRole("option")[0]).toHaveAttribute("aria-selected", "true");

      await user.type(input, "sett");
      await user.keyboard("{Enter}");
      await waitFor(() => expect(router.state.location.pathname).toBe("/settings"));
      expect(screen.queryByRole("dialog", { name: "Command palette" })).toBeNull();

      dialog = await openPalette(user);
      await user.keyboard("{Escape}");
      await waitFor(() => expect(dialog).not.toBeInTheDocument());
    });

    it("finds a session by its title and opens it", async () => {
      const user = userEvent.setup();
      const { router } = await renderApp("/changelog");
      const dialog = await openPalette(user);

      await user.type(within(dialog).getByRole("combobox"), "Beta");
      await waitFor(() =>
        expect(list).toHaveBeenCalledWith(expect.objectContaining({ search: "Beta" }), expect.anything()),
      );
      await user.click(await within(dialog).findByRole("option", { name: /Beta session/ }));

      await waitFor(() => expect(router.state.location.pathname).toBe("/sessions/b"));
    });

    it("does not stack the palette on another dialog, but toggles itself closed", async () => {
      const user = userEvent.setup();
      await renderApp("/changelog");
      await user.keyboard("?");
      await screen.findByRole("dialog", { name: "Keyboard shortcuts" });

      await user.keyboard("{Control>}k{/Control}");
      expect(screen.queryByRole("dialog", { name: "Command palette" })).toBeNull();
      expect(screen.getByRole("dialog", { name: "Keyboard shortcuts" })).toBeInTheDocument();
      await user.keyboard("{Escape}");
      await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());

      await openPalette(user);
      await user.keyboard("{Control>}k{/Control}");
      await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    });

    it("shows shortcut hints only while single-key shortcuts are on", async () => {
      const user = userEvent.setup();
      const { unmount } = await renderApp("/changelog");
      const dialog = await openPalette(user);
      expect(within(dialog).getByText("G H")).toBeInTheDocument();
      expect(within(dialog).getAllByText("Settings", { selector: "span" }).length).toBeGreaterThan(0);
      unmount();

      window.localStorage.setItem("si-single-key-shortcuts", "off");
      await renderApp("/changelog");
      const offDialog = await openPalette(user);
      expect(within(offDialog).queryByText("G H")).toBeNull();
      // Context that is not a shortcut stays.
      expect(within(offDialog).getAllByText("Settings", { selector: "span" }).length).toBeGreaterThan(0);
    });

    it("opens from the search button and runs an action", async () => {
      const user = userEvent.setup();
      await renderApp("/changelog");
      await user.click(screen.getByRole("button", { name: "Search and commands" }));
      const dialog = await screen.findByRole("dialog", { name: "Command palette" });

      await user.type(within(dialog).getByRole("combobox"), "theme");
      await user.keyboard("{Enter}");

      await waitFor(() => expect(document.documentElement.classList.contains("dark")).toBe(true));
    });
  });

  describe("single-key shortcuts", () => {
    it("navigate with G then a key, only to pages that exist", async () => {
      const user = userEvent.setup();
      const { router } = await renderApp("/changelog");

      await user.keyboard("g,");
      await waitFor(() => expect(router.state.location.pathname).toBe("/settings"));
      await user.keyboard("gs");
      await waitFor(() => expect(router.state.location.pathname).toBe("/sessions"));
      await user.keyboard("gx");
      expect(router.state.location.pathname).toBe("/sessions");
    });

    it("toggle the theme with T and the sidebar with [", async () => {
      const user = userEvent.setup();
      await renderApp("/changelog");

      await user.keyboard("t");
      await waitFor(() => expect(document.documentElement.classList.contains("dark")).toBe(true));
      await user.keyboard("t");
      await waitFor(() => expect(document.documentElement.classList.contains("dark")).toBe(false));

      await user.keyboard("[[");
      expect(window.localStorage.getItem("si-sidebar")).toBe("collapsed");
    });

    it("focus the list search field with /", async () => {
      const user = userEvent.setup();
      await renderApp("/sessions");
      const search = await screen.findByRole("searchbox", { name: "Search sessions" });

      await user.keyboard("/");
      expect(search).toHaveFocus();
    });

    it("never fire in a text field", async () => {
      const user = userEvent.setup();
      const { router } = await renderApp("/sessions");
      const search = await screen.findByRole("searchbox", { name: "Search sessions" });
      await user.click(search);

      await user.keyboard("t?g,");
      expect(search).toHaveValue("t?g,");
      expect(router.state.location.pathname).toBe("/sessions");
      expect(document.documentElement.classList.contains("dark")).toBe(false);
      expect(screen.queryByRole("dialog")).toBeNull();
    });

    it("do not fire while a dialog has focus", async () => {
      const user = userEvent.setup();
      await renderApp("/changelog");
      await user.keyboard("?");
      await screen.findByRole("dialog", { name: "Keyboard shortcuts" });

      await user.keyboard("t");
      expect(document.documentElement.classList.contains("dark")).toBe(false);
    });

    it("are off when the preference is off, while Ctrl+K and Esc stay on", async () => {
      const user = userEvent.setup();
      const { router } = await renderApp("/changelog");
      await user.click(screen.getByRole("button", { name: "Keyboard shortcuts" }));
      const dialog = await screen.findByRole("dialog", { name: "Keyboard shortcuts" });
      const toggle = within(dialog).getByRole("switch", { name: "Single-key shortcuts" });
      expect(toggle).toBeChecked();

      await user.click(toggle);
      expect(window.localStorage.getItem("si-single-key-shortcuts")).toBe("off");
      await user.keyboard("{Escape}");
      await waitFor(() => expect(dialog).not.toBeInTheDocument());

      await user.keyboard("?");
      await user.keyboard("t");
      await user.keyboard("g,");
      expect(screen.queryByRole("dialog")).toBeNull();
      expect(document.documentElement.classList.contains("dark")).toBe(false);
      expect(router.state.location.pathname).toBe("/changelog");

      await openPalette(user);
      await user.keyboard("{Escape}");
      await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    });

    it("start off when stored as off, and the help dialog can switch them back on", async () => {
      window.localStorage.setItem("si-single-key-shortcuts", "off");
      const user = userEvent.setup();
      await renderApp("/changelog");

      await user.keyboard("t");
      expect(document.documentElement.classList.contains("dark")).toBe(false);

      await user.click(screen.getByRole("button", { name: "Keyboard shortcuts" }));
      await user.click(await screen.findByRole("switch", { name: "Single-key shortcuts" }));
      await user.keyboard("{Escape}");
      await user.keyboard("t");
      await waitFor(() => expect(document.documentElement.classList.contains("dark")).toBe(true));
    });

    it("confirms the switch with a toast", async () => {
      const user = userEvent.setup();
      await renderApp("/changelog");
      await user.click(screen.getByRole("button", { name: "Keyboard shortcuts" }));
      await user.click(await screen.findByRole("switch", { name: "Single-key shortcuts" }));

      expect(vi.mocked(showToast)).toHaveBeenCalledWith("success", "Single-key shortcuts turned off.");
    });

    it("leave a focused select trigger to its own typeahead", async () => {
      const user = userEvent.setup();
      await renderApp("/sessions");
      const trigger = await screen.findByRole("combobox", { name: "Rows per page" });
      trigger.focus();

      await user.keyboard("t");
      expect(document.documentElement.classList.contains("dark")).toBe(false);
    });

    it("are all listed in the help dialog", async () => {
      const user = userEvent.setup();
      await renderApp("/changelog");
      await user.keyboard("?");
      const dialog = await screen.findByRole("dialog", { name: "Keyboard shortcuts" });

      for (const action of ["Open the command palette", "Go to Home", "Go to Sessions", "Go to Settings"]) {
        expect(within(dialog).getByRole("cell", { name: action })).toBeInTheDocument();
      }
    });
  });
});
