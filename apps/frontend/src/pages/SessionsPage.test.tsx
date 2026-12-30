import { act, fireEvent, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import { makeDetail, makeSummary } from "@/common/testSetup/fixtures";
import { renderApp } from "@/common/testSetup/renderHelpers";
import { overviewApi } from "@/features/overview/api";
import { sessionsApi } from "@/features/sessions/api/sessionsApi";
import { forgetSearches } from "@/features/sessions/searchTexts";
import { settingsApi } from "@/features/settings/api/settingsApi";
import { ApiError } from "@/infrastructure/api";
import type { SessionsQuery } from "@/features/sessions/schemas";

vi.mock("@/features/sessions/api/sessionsApi", () => ({ sessionsApi: { list: vi.fn(), get: vi.fn() } }));

vi.mock("@/features/settings/api/settingsApi", () => ({ settingsApi: { get: vi.fn(), setTerminal: vi.fn() } }));

const list = vi.mocked(sessionsApi.list);
const get = vi.mocked(sessionsApi.get);

const pageOf = (query: SessionsQuery) => ({
  items:
    query.page === 1
      ? [
          makeSummary({ id: "a", title: "Alpha session", latestReportStatus: "succeeded" }),
          makeSummary({ id: "b", title: "Beta session", source: "claude" }),
        ]
      : [makeSummary({ id: "c", title: "Gamma session" })],
  page: query.page,
  pageSize: query.pageSize,
  totalCount: 3,
  totalPages: 2,
});

// Warm the lazily-loaded route chunks so the first test is not racing the module transform.
beforeAll(() => Promise.all([import("./SessionDetailPage"), import("./SessionsPage")]), 30_000);

describe("SessionsPage", () => {
  beforeEach(() => {
    list.mockReset();
    list.mockImplementation((query) => Promise.resolve(pageOf(query)));
    vi.mocked(settingsApi.get).mockResolvedValue({
      terminal: "wt",
      terminals: [{ id: "wt", label: "Windows Terminal", available: true }],
      notifications: { enabled: false, windowsState: "unknown" },
    });
    get.mockReset();
    get.mockImplementation((id) => Promise.resolve(makeDetail({ id, title: `${id} detail title` })));
  });

  it("renders one table row per session with formatted values", async () => {
    renderApp("/sessions");
    const table = await screen.findByRole("table");
    // The link carries the list's current filters, so closing the panel or going back keeps them.
    expect(within(table).getByRole("link", { name: "Alpha session" })).toHaveAttribute(
      "href",
      expect.stringMatching(/^\/sessions\/a(\?|$)/),
    );
    expect(within(table).getByRole("link", { name: "Beta session" })).toBeInTheDocument();
    expect(within(table).getAllByText("1.2M")).toHaveLength(2);
    expect(within(table).getAllByText("3m 12s")).toHaveLength(2);
    expect(within(table).getByText("Report ready")).toBeInTheDocument();
    expect(within(table).getByText("Claude")).toBeInTheDocument();
  });

  it("renders every column header in order with one cell per header in each row", async () => {
    renderApp("/sessions");
    const table = await screen.findByRole("table");
    const headers = within(table).getAllByRole("columnheader");
    expect(headers.map((h) => h.textContent?.trim())).toEqual([
      "Source",
      "Title",
      "Project",
      "Last active",
      "Started",
      "Duration",
      "Models",
      "Tokens",
      "Tools",
      "Hooks",
      "Guards",
      "Subagents",
      "Report",
    ]);
    const rows = within(table).getAllByRole("row").slice(1);
    expect(rows).toHaveLength(2);
    for (const row of rows) expect(within(row).getAllByRole("cell")).toHaveLength(headers.length);
  });

  it("marks only the active sort column with aria-sort and moves it when another column is sorted", async () => {
    const user = userEvent.setup();
    renderApp("/sessions?sort=totalTokens&direction=asc");
    const table = await screen.findByRole("table");
    const sorted = () =>
      within(table)
        .getAllByRole("columnheader")
        .filter((h) => h.hasAttribute("aria-sort"))
        .map((h) => [h.textContent?.trim(), h.getAttribute("aria-sort")]);
    expect(sorted()).toEqual([["Tokens", "ascending"]]);

    await user.click(screen.getByRole("button", { name: "Sort by Duration" }));

    await waitFor(() => expect(sorted()).toEqual([["Duration", "descending"]]));
  });

  it("moves to the next page and keeps it in the URL", async () => {
    const user = userEvent.setup();
    const { router } = renderApp("/sessions");
    await screen.findByRole("table");

    await user.click(screen.getByRole("button", { name: /next/i }));

    expect((await screen.findAllByText("Gamma session")).length).toBeGreaterThan(0);
    expect(router.state.location.search).toMatchObject({ page: 2 });
    expect(list).toHaveBeenLastCalledWith(expect.objectContaining({ page: 2 }), expect.anything());
    expect(screen.getByRole("button", { name: /next/i })).toBeDisabled();
  });

  it("restores state from the URL and falls back on invalid params", async () => {
    renderApp("/sessions?page=2&source=claude&sort=totalTokens&direction=asc&pageSize=999");
    await screen.findByRole("table");
    expect(list).toHaveBeenCalledWith(
      expect.objectContaining({ page: 2, source: "claude", sort: "totalTokens", direction: "asc", pageSize: 25 }),
      expect.anything(),
    );
    expect(screen.getByRole("columnheader", { name: /tokens/i })).toHaveAttribute("aria-sort", "ascending");
  });

  it("sorts by a column, resetting to page 1 and flipping direction on repeat clicks", async () => {
    const user = userEvent.setup();
    const { router } = renderApp("/sessions?page=2");
    await screen.findByRole("table");

    await user.click(screen.getByRole("button", { name: "Sort by Tokens" }));
    await waitFor(() =>
      expect(router.state.location.search).toMatchObject({ sort: "totalTokens", direction: "desc", page: 1 }),
    );

    await user.click(screen.getByRole("button", { name: "Sort by Tokens" }));
    await waitFor(() => expect(router.state.location.search).toMatchObject({ direction: "asc" }));
  });

  const askedFor = (expected: Partial<SessionsQuery>) =>
    waitFor(() => expect(list).toHaveBeenLastCalledWith(expect.objectContaining(expected), expect.anything()));

  it("debounces the search box into the request for the list", async () => {
    const user = userEvent.setup();
    const { router } = renderApp("/sessions?page=2");
    await screen.findByRole("table");

    await user.type(screen.getByRole("searchbox", { name: "Search sessions" }), "alp");

    await askedFor({ search: "alp" });
    expect(router.state.location.search).toMatchObject({ page: 1 });
  });

  it("shows an empty state", async () => {
    list.mockResolvedValue({ items: [], page: 1, pageSize: 25, totalCount: 0, totalPages: 0 });
    renderApp("/sessions");
    expect(await screen.findByText("No sessions found")).toBeInTheDocument();
  });

  it("shows an error state with retry", async () => {
    const user = userEvent.setup();
    list.mockRejectedValueOnce(new Error("backend down"));
    renderApp("/sessions");
    expect(await screen.findByText("backend down")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Try again" }));
    expect(await screen.findByRole("table")).toBeInTheDocument();
  });

  it("shows the search of the entry in the box after Back during typing, and keeps it there", async () => {
    const user = userEvent.setup();
    const { router } = renderApp("/sessions");
    const box = await screen.findByRole("searchbox", { name: "Search sessions" });

    await user.type(box, "zeta");
    await askedFor({ search: "zeta" });
    // The echo of our own change must not rewrite what is typed meanwhile.
    await user.type(box, "x");
    expect(box).toHaveValue("zetax");

    router.history.back();
    await askedFor({ search: "" });
    await waitFor(() => expect(box).toHaveValue(""));
    // The pending edit must not come back after the debounce time.
    await new Promise((resolve) => setTimeout(resolve, 600));
    expect(list).toHaveBeenLastCalledWith(expect.objectContaining({ search: "" }), expect.anything());
    expect(box).toHaveValue("");
  });

  it("shows the search of the entry in the box after Back, without fighting the typing", async () => {
    const user = userEvent.setup();
    const { router } = renderApp("/sessions");
    const box = await screen.findByRole("searchbox", { name: "Search sessions" });

    await user.type(box, "zeta");
    await askedFor({ search: "zeta" });
    // The echo of our own change must not rewrite what is typed meanwhile.
    await user.type(box, "x");
    expect(box).toHaveValue("zetax");
    await askedFor({ search: "zetax" });

    router.history.back();
    await askedFor({ search: "zeta" });
    await waitFor(() => expect(box).toHaveValue("zeta"));
  });

  describe("the search text stays out of the address", () => {
    const TEXT = "zebrafish";
    const searchBox = () => screen.findByRole("searchbox", { name: "Search sessions" });

    /** Everything a browser could write to disk for the open page. */
    const written = (router: ReturnType<typeof renderApp>["router"]) =>
      JSON.stringify([
        router.history.location.href,
        router.state.location.href,
        router.state.location.state,
        Object.entries(window.localStorage),
        Object.entries(window.sessionStorage),
        screen.queryAllByRole("link").map((link) => link.getAttribute("href")),
      ]);

    const searched = async (path = "/sessions") => {
      const user = userEvent.setup();
      const view = renderApp(path);
      await user.type(await searchBox(), TEXT);
      await askedFor({ search: TEXT });
      return { user, ...view };
    };

    beforeEach(() => forgetSearches());

    it("is in no address, state or storage after searching, sorting, paging and opening a session", async () => {
      const { user, router } = await searched();
      expect(written(router)).not.toContain(TEXT);
      expect(router.state.location.search).toHaveProperty("searchKey");

      await user.click(screen.getByRole("button", { name: "Sort by Tokens" }));
      await askedFor({ search: TEXT, sort: "totalTokens" });
      await user.click(screen.getByRole("button", { name: /next/i }));
      await askedFor({ search: TEXT, page: 2 });
      expect(written(router)).not.toContain(TEXT);

      await user.click(await screen.findByRole("link", { name: "Gamma session" }));
      await screen.findByRole("heading", { name: "c detail title" });
      expect(written(router)).not.toContain(TEXT);
      await user.click(screen.getByRole("button", { name: "Close the panel" }));
      await waitFor(() => expect(router.state.location.pathname).toBe("/sessions"));
      expect(written(router)).not.toContain(TEXT);
      expect(await searchBox()).toHaveValue(TEXT);
      expect(list).toHaveBeenLastCalledWith(expect.objectContaining({ search: TEXT, page: 2 }), expect.anything());
    });

    it("turns off the browser's own memory of the search field", async () => {
      renderApp("/sessions");
      expect(await searchBox()).toHaveAttribute("autocomplete", "off");
    });

    it("asks for page 1 with a new text, never the new text with the old page", async () => {
      await searched("/sessions?page=2");
      const asked = list.mock.calls.map(([query]) => query).filter((query) => query.search !== "");
      expect(asked.length).toBeGreaterThan(0);
      expect(asked.every((query) => query.page === 1)).toBe(true);
    });

    it("comes back with Back after a visit to another page", async () => {
      const { router } = await searched();
      await act(() => router.navigate({ to: "/nowhere" as "/" }));
      await screen.findByRole("heading", { name: "Page not found" });
      list.mockClear();

      act(() => router.history.back());

      await askedFor({ search: TEXT });
      expect(await searchBox()).toHaveValue(TEXT);
    });

    it("keeps each entry its own text and page with Back and Forward", async () => {
      const { user, router } = await searched();
      await user.click(screen.getByRole("button", { name: /next/i }));
      await askedFor({ search: TEXT, page: 2 });
      await user.clear(await searchBox());
      await user.type(await searchBox(), "otter");
      await askedFor({ search: "otter", page: 1 });

      act(() => router.history.back());
      await askedFor({ search: TEXT, page: 2 });
      expect(await searchBox()).toHaveValue(TEXT);

      act(() => router.history.forward());
      await askedFor({ search: "otter", page: 1 });
      expect(await searchBox()).toHaveValue("otter");
    });

    it.each([
      [
        "the sidebar",
        async (user: ReturnType<typeof userEvent.setup>) => {
          await user.click(
            within(screen.getByRole("navigation", { name: "Main navigation" })).getByRole("link", { name: "Sessions" }),
          );
        },
      ],
      [
        "the shortcut",
        async (user: ReturnType<typeof userEvent.setup>) => {
          await user.click(document.body);
          await user.keyboard("gs");
        },
      ],
      [
        "the command palette",
        async (user: ReturnType<typeof userEvent.setup>) => {
          await user.click(screen.getByRole("button", { name: "Search and commands" }));
          await user.click(await screen.findByRole("option", { name: /^Sessions/ }));
        },
      ],
      [
        "the breadcrumb above an open session",
        async (user: ReturnType<typeof userEvent.setup>) => {
          await user.click(screen.getByRole("link", { name: "Alpha session" }));
          await screen.findByRole("heading", { name: "a detail title" });
          await user.click(
            within(screen.getByRole("navigation", { name: "Breadcrumb" })).getByRole("link", { name: "Sessions" }),
          );
        },
      ],
    ])("starts without a text from %s", async (_name, open) => {
      const { user, router } = await searched();

      await open(user);

      await waitFor(() => expect(router.state.location.search).not.toHaveProperty("searchKey"));
      await askedFor({ search: "" });
      expect(router.state.location.pathname).toBe("/sessions");
      await waitFor(async () => expect(await searchBox()).toHaveValue(""));
    });

    it.each([
      ["the not-found page", "/nowhere", "Back to sessions"],
      ["the dashboard", "/", /all sessions/i],
    ])("starts without a text from %s", async (_name, path, link) => {
      // The card of the recent sessions shows once the overview has loaded.
      vi.spyOn(overviewApi, "get").mockResolvedValue({
        generatedAt: "2026-11-12T10:00:00Z",
        totalSessions: 0,
        recentlyActiveSessions: 0,
        previousWeekActiveSessions: 0,
        totalTokens: 0,
        toolCalls: 0,
        toolFailures: 0,
        hooks: 0,
        hookFailures: 0,
        sessionsWithVersionEvidence: 0,
        attributedHealthEvents: 0,
        totalHealthEvents: 0,
        recentSessions: [],
        harnessVersions: [],
      });
      const { user, router } = await searched();
      await act(() => router.navigate({ to: path as "/" }));

      await user.click(await screen.findByRole("link", { name: link }));

      expect(await searchBox()).toHaveValue("");
      expect(router.state.location.search).not.toHaveProperty("searchKey");
      await askedFor({ search: "" });
    });

    it("is gone after a reload, while the filters, sort and page stay", async () => {
      const first = await searched("/sessions?source=claude&sort=totalTokens");
      await first.user.click(screen.getByRole("button", { name: /next/i }));
      await askedFor({ search: TEXT, page: 2 });
      const address = first.router.state.location.href;
      first.unmount();
      forgetSearches();
      list.mockClear();

      renderApp(address);

      expect(await searchBox()).toHaveValue("");
      await askedFor({ search: "", page: 2, source: "claude", sort: "totalTokens" });
      expect(list.mock.calls.every(([query]) => query.search === "")).toBe(true);
    });

    it.each([
      ["/sessions?search=zebrafish&page=2", "/sessions", "zebrafish"],
      ["/sessions/a?search=zebrafish&page=2", "/sessions/a", "zebrafish"],
      ["/sessions?search=123&page=2", "/sessions", "123"],
    ])("reads the text of the old address %s once and takes it out", async (old, pathname, text) => {
      const { router } = renderApp(old);

      expect(await searchBox()).toHaveValue(text);
      expect(list.mock.calls[0]?.[0]).toMatchObject({ search: text, page: 2 });
      expect(router.history.location.pathname).toBe(pathname);
      expect(router.history.location.search).not.toContain(text);
      expect(router.state.location.search).not.toHaveProperty("search");
      expect(router.state.location.search).toHaveProperty("searchKey");
      expect(router.history.length).toBe(1);
    });

    it("takes the text out of an old address that Back reaches", async () => {
      const { router } = renderApp("/nowhere");
      await screen.findByRole("heading", { name: "Page not found" });
      // Two pushes in one go, so the old address is still an entry of the history when Back reaches it.
      act(() => {
        router.history.push(`/sessions?search=${TEXT}`);
        router.history.push("/nowhere-else");
      });
      await screen.findByRole("heading", { name: "Page not found" });

      act(() => router.history.back());

      expect(await searchBox()).toHaveValue(TEXT);
      await waitFor(() => expect(router.history.location.href).not.toContain(TEXT));
      expect(router.history.length).toBe(3);
    });

    it("keeps the scroll position per filter set, the text included", async () => {
      const { user } = await searched();
      const scroller = (await screen.findByRole("table")).closest("[aria-busy]") as HTMLElement;
      Object.defineProperty(scroller, "scrollTop", { value: 40, writable: true });
      fireEvent.scroll(scroller);

      await user.clear(await searchBox());
      await user.type(await searchBox(), "otter");
      await askedFor({ search: "otter" });
      await waitFor(() => expect(scroller.scrollTop).toBe(0));
      await user.clear(await searchBox());
      await user.type(await searchBox(), TEXT);
      await askedFor({ search: TEXT });

      await waitFor(() => expect(scroller.scrollTop).toBe(40));
    });
  });

  describe("master-detail", () => {
    const columnNames = () =>
      within(screen.getByRole("table"))
        .getAllByRole("columnheader")
        .map((h) => h.textContent?.trim());

    it("sets source=copilot in the URL when Copilot is picked in the source filter", async () => {
      const user = userEvent.setup();
      const { router } = renderApp("/sessions");
      await screen.findByRole("table");

      await user.click(screen.getByRole("radio", { name: "Copilot" }));

      await waitFor(() => expect(router.state.location.search).toMatchObject({ source: "copilot" }));
      expect(screen.getByRole("radio", { name: "Copilot" })).toBeChecked();
    });

    it("opens the detail in a side panel when a row is clicked, keeping the list and its filters", async () => {
      const user = userEvent.setup();
      const { router } = renderApp("/sessions?source=claude&sort=totalTokens&direction=asc");
      await screen.findByRole("table");

      await user.click(screen.getByRole("link", { name: "Alpha session" }));

      expect(await screen.findByRole("heading", { name: "a detail title" })).toBeInTheDocument();
      expect(router.state.location.pathname).toBe("/sessions/a");
      expect(router.state.location.search).toMatchObject({ source: "claude", sort: "totalTokens", direction: "asc" });
      expect(screen.getByRole("table")).toBeInTheDocument();
      expect(screen.getByRole("link", { name: "Alpha session" }).closest("tr")).toHaveAttribute(
        "data-state",
        "selected",
      );
    });

    it("hides the columns the panel repeats while it is open", async () => {
      renderApp("/sessions/a");
      await screen.findByRole("heading", { name: "a detail title" });
      const names = columnNames();
      expect(names).toEqual(expect.arrayContaining(["Title", "Last active", "Tokens"]));
      expect(names).not.toContain("Hooks");
      expect(names).not.toContain("Guards");
      expect(names).not.toContain("Models");
    });

    it("deep-links /sessions/$sessionId into the open panel", async () => {
      renderApp("/sessions/b");

      expect(await screen.findByRole("heading", { name: "b detail title" })).toBeInTheDocument();
      expect(await screen.findByRole("table")).toBeInTheDocument();
    });

    it("moves focus between rows with J, K and the arrow keys while the table has focus", async () => {
      const user = userEvent.setup();
      renderApp("/sessions");
      const alpha = await screen.findByRole("link", { name: "Alpha session" });
      const beta = screen.getByRole("link", { name: "Beta session" });

      alpha.focus();
      await user.keyboard("j");
      expect(beta).toHaveFocus();
      await user.keyboard("k");
      expect(alpha).toHaveFocus();
      await user.keyboard("{ArrowDown}");
      expect(beta).toHaveFocus();
    });

    it("opens the focused row with Enter, widens it with a second Enter, and narrows then closes with Esc", async () => {
      const user = userEvent.setup();
      const { router } = renderApp("/sessions?source=claude");
      await screen.findByRole("table");
      const link = screen.getByRole("link", { name: "Beta session" });

      link.focus();
      await user.keyboard("{Enter}");
      expect(await screen.findByRole("heading", { name: "b detail title" })).toBeInTheDocument();
      expect(screen.getByRole("complementary", { name: "Session detail" })).toHaveAttribute("data-width", "narrow");

      screen.getByRole("link", { name: "Beta session" }).focus();
      await user.keyboard("{Enter}");
      expect(screen.getByRole("complementary", { name: "Session detail" })).toHaveAttribute("data-width", "wide");

      await user.keyboard("{Escape}");
      expect(screen.getByRole("complementary", { name: "Session detail" })).toHaveAttribute("data-width", "narrow");

      await user.keyboard("{Escape}");
      await waitFor(() => expect(router.state.location.pathname).toBe("/sessions"));
      expect(router.state.location.search).toMatchObject({ source: "claude" });
      expect(screen.queryByRole("complementary", { name: "Session detail" })).not.toBeInTheDocument();
    });

    it("switches tabs with the number keys while the tab list has focus", async () => {
      const user = userEvent.setup();
      renderApp("/sessions/a");
      const tabs = await screen.findAllByRole("tab");
      expect(tabs[0]).toHaveAttribute("aria-selected", "true");

      tabs[0]?.focus();
      await user.keyboard("2");

      await waitFor(() => expect(tabs[1]).toHaveAttribute("aria-selected", "true"));
    });

    describe("keeps the open session while the list changes", () => {
      const keepsPanel = async (
        act: (user: ReturnType<typeof userEvent.setup>) => Promise<void>,
        expected: Record<string, unknown>,
      ) => {
        const user = userEvent.setup();
        const { router } = renderApp("/sessions/a");
        await screen.findByRole("heading", { name: "a detail title" });
        await act(user);
        // Wait for the new value itself: every key has a default, so the key is there from the start.
        await waitFor(() => expect(router.state.location.search).toMatchObject(expected));
        expect(router.state.location.pathname).toBe("/sessions/a");
        expect(screen.getByRole("complementary", { name: "Session detail" })).toBeInTheDocument();
      };

      it("when sorting", () =>
        keepsPanel(
          async (user) => {
            await user.click(await screen.findByRole("button", { name: "Sort by Tokens" }));
          },
          { sort: "totalTokens" },
        ));

      it("when picking a source chip", () =>
        keepsPanel(
          async (user) => {
            await user.click(await screen.findByRole("radio", { name: "Claude" }));
          },
          { source: "claude" },
        ));

      it("when paging", () =>
        keepsPanel(
          async (user) => {
            await user.click(await screen.findByRole("button", { name: /next/i }));
          },
          { page: 2 },
        ));

      it("when changing the page size", () =>
        keepsPanel(
          async (user) => {
            await user.click(await screen.findByRole("combobox", { name: "Rows per page" }));
            await user.click(await screen.findByRole("option", { name: "50 / page" }));
          },
          { pageSize: 50 },
        ));

      it("when searching", () =>
        keepsPanel(
          async (user) => {
            await user.type(await screen.findByRole("searchbox", { name: "Search sessions" }), "alp");
            await askedFor({ search: "alp" });
          },
          { page: 1 },
        ));

      it("even when the filter removes the open session from the list", async () => {
        const user = userEvent.setup();
        list.mockImplementation((query) =>
          Promise.resolve({
            ...pageOf(query),
            items:
              query.source === "claude"
                ? [makeSummary({ id: "b", title: "Beta session", source: "claude" })]
                : pageOf(query).items,
          }),
        );
        const { router } = renderApp("/sessions/a");
        await screen.findByRole("heading", { name: "a detail title" });

        await user.click(screen.getByRole("radio", { name: "Claude" }));

        await waitFor(() => expect(screen.queryByRole("link", { name: "Alpha session" })).not.toBeInTheDocument());
        expect(router.state.location.pathname).toBe("/sessions/a");
        expect(screen.getByRole("heading", { name: "a detail title" })).toBeInTheDocument();
      });
    });

    it("lets the keyboard work after a mouse click: the row link takes focus, Esc closes and returns focus", async () => {
      const user = userEvent.setup();
      const { router } = renderApp("/sessions");
      await screen.findByRole("table");

      await user.click(screen.getAllByText("C:\\git\\demo")[0] as HTMLElement);
      await screen.findByRole("heading", { name: "a detail title" });
      expect(screen.getByRole("link", { name: "Alpha session" })).toHaveFocus();

      await user.keyboard("{Escape}");
      await waitFor(() => expect(router.state.location.pathname).toBe("/sessions"));
      expect(screen.getByRole("link", { name: "Alpha session" })).toHaveFocus();
    });

    it("keeps one row link in the tab order, the open row's", async () => {
      renderApp("/sessions/b");
      await screen.findByRole("heading", { name: "b detail title" });
      const tabbable = within(screen.getByRole("table"))
        .getAllByRole("link")
        .filter((link) => link.tabIndex === 0);
      expect(tabbable.map((link) => link.textContent)).toEqual(["Beta session"]);
    });

    it("leaves Esc to a text field inside the panel", async () => {
      const user = userEvent.setup();
      const { router } = renderApp("/sessions/a");
      await screen.findByRole("heading", { name: "a detail title" });
      // No text field lives in the panel yet; a later one (a finding's note) must keep its own Esc.
      const field = document.createElement("textarea");
      screen.getByRole("complementary", { name: "Session detail" }).appendChild(field);

      field.focus();
      await user.keyboard("{Escape}");

      expect(router.state.location.pathname).toBe("/sessions/a");
    });

    it("leaves Esc to an open menu inside the panel", async () => {
      const user = userEvent.setup();
      const { router } = renderApp("/sessions/a");
      await screen.findByRole("heading", { name: "a detail title" });

      await user.click(await screen.findByRole("button", { name: "Choose terminal" }));
      await screen.findByRole("menu");
      await user.keyboard("{Escape}");

      await waitFor(() => expect(screen.queryByRole("menu")).not.toBeInTheDocument());
      expect(router.state.location.pathname).toBe("/sessions/a");
    });

    it("returns focus to the row when the panel is closed with its close button", async () => {
      const user = userEvent.setup();
      const { router } = renderApp("/sessions/a");
      await screen.findByRole("heading", { name: "a detail title" });

      await user.click(screen.getByRole("button", { name: "Close the panel" }));

      await waitFor(() => expect(router.state.location.pathname).toBe("/sessions"));
      expect(screen.getByRole("link", { name: "Alpha session" })).toHaveFocus();
    });

    describe("tooltips", () => {
      const spies: Array<{ mockRestore: () => void }> = [];
      const truncation = (truncated: boolean) => {
        spies.push(
          vi.spyOn(HTMLElement.prototype, "scrollWidth", "get").mockReturnValue(truncated ? 300 : 50),
          vi.spyOn(HTMLElement.prototype, "clientWidth", "get").mockReturnValue(100),
        );
      };
      afterEach(() => {
        for (const spy of spies.splice(0)) spy.mockRestore();
      });
      const settle = () => new Promise((resolve) => setTimeout(resolve, 60));
      const projectCell = () => screen.getAllByText("C:\\git\\demo")[0] as HTMLElement;

      it("shows the full title when J or K lands on a truncated title", async () => {
        truncation(true);
        const user = userEvent.setup();
        renderApp("/sessions");
        (await screen.findByRole("link", { name: "Alpha session" })).focus();

        await user.keyboard("j");

        expect(await screen.findByRole("tooltip")).toHaveTextContent("Beta session");
      });

      it("shows no tooltip for a title that is not truncated", async () => {
        truncation(false);
        const user = userEvent.setup();
        renderApp("/sessions");
        (await screen.findByRole("link", { name: "Alpha session" })).focus();

        await user.keyboard("j");
        await settle();

        expect(screen.queryByRole("tooltip")).not.toBeInTheDocument();
      });

      it("shows no tooltip when a click on the row focuses its link", async () => {
        truncation(true);
        const user = userEvent.setup();
        renderApp("/sessions");
        await screen.findByRole("table");

        await user.click(projectCell());
        await screen.findByRole("heading", { name: "a detail title" });
        await settle();

        expect(screen.getByRole("link", { name: "Alpha session" })).toHaveFocus();
        expect(screen.queryByRole("tooltip")).not.toBeInTheDocument();
      });

      it("shows the full project path on hover when it is truncated", async () => {
        truncation(true);
        const user = userEvent.setup();
        renderApp("/sessions");
        await screen.findByRole("table");

        await user.hover(projectCell());

        expect(await screen.findByRole("tooltip")).toHaveTextContent("C:\\git\\demo");
      });

      it("shows no project tooltip when the path is not truncated", async () => {
        truncation(false);
        const user = userEvent.setup();
        renderApp("/sessions");
        await screen.findByRole("table");

        await user.hover(projectCell());
        await settle();

        expect(screen.queryByRole("tooltip")).not.toBeInTheDocument();
      });

      it("lists every model in a tooltip on the models cell", async () => {
        truncation(true);
        list.mockImplementation((query) =>
          Promise.resolve({
            ...pageOf(query),
            items: [makeSummary({ id: "a", title: "Alpha session", models: ["gpt-5", "claude-sonnet"] })],
          }),
        );
        const user = userEvent.setup();
        renderApp("/sessions");
        await screen.findByRole("table");

        await user.hover(screen.getByText("gpt-5 +1"));

        expect(await screen.findByRole("tooltip")).toHaveTextContent("gpt-5, claude-sonnet");
      });

      it("names the Close button on hover", async () => {
        const user = userEvent.setup();
        renderApp("/sessions/a");
        await screen.findByRole("heading", { name: "a detail title" });

        await user.hover(screen.getByRole("button", { name: "Close the panel" }));

        expect(await screen.findByRole("tooltip")).toHaveTextContent("Close the panel (Esc)");
      });

      it("names the Widen button on keyboard focus", async () => {
        renderApp("/sessions/a");
        await screen.findByRole("heading", { name: "a detail title" });

        screen.getByRole("button", { name: "Widen the panel" }).focus();

        expect(await screen.findByRole("tooltip")).toHaveTextContent("Widen the panel");
      });

      it("names the Narrow button on hover once the panel is wide", async () => {
        const user = userEvent.setup();
        renderApp("/sessions/a");
        await screen.findByRole("heading", { name: "a detail title" });
        await user.click(screen.getByRole("button", { name: "Widen the panel" }));
        // A click closes the tooltip; it opens again once the pointer has left and come back.
        await user.unhover(screen.getByRole("button", { name: "Narrow the panel" }));

        await user.hover(screen.getByRole("button", { name: "Narrow the panel" }));

        expect(await screen.findByRole("tooltip")).toHaveTextContent("Narrow the panel");
      });
    });

    it("closes the panel with Esc while focus is in the toolbar", async () => {
      const user = userEvent.setup();
      const { router } = renderApp("/sessions/a");
      await screen.findByRole("heading", { name: "a detail title" });

      await user.click(screen.getByRole("radio", { name: "Claude" }));
      await user.keyboard("{Escape}");

      await waitFor(() => expect(router.state.location.pathname).toBe("/sessions"));
    });

    describe("returns focus to the list when the open row is not in it", () => {
      it("after Back to sessions on a missing session", async () => {
        get.mockRejectedValue(new ApiError("nope", 404, "Not Found", null));
        const user = userEvent.setup();
        const { router } = renderApp("/sessions/missing");

        await user.click(await screen.findByRole("button", { name: "Back to sessions" }));

        await waitFor(() => expect(router.state.location.pathname).toBe("/sessions"));
        expect(screen.getByRole("link", { name: "Alpha session" })).toHaveFocus();
      });

      it("after Close when a filter removed the open session", async () => {
        list.mockImplementation((query) =>
          Promise.resolve({
            ...pageOf(query),
            items:
              query.source === "claude"
                ? [makeSummary({ id: "b", title: "Beta session", source: "claude" })]
                : pageOf(query).items,
          }),
        );
        const user = userEvent.setup();
        const { router } = renderApp("/sessions/a");
        await screen.findByRole("heading", { name: "a detail title" });
        await user.click(screen.getByRole("radio", { name: "Claude" }));
        await waitFor(() => expect(screen.queryByRole("link", { name: "Alpha session" })).not.toBeInTheDocument());

        await user.click(screen.getByRole("button", { name: "Close the panel" }));

        await waitFor(() => expect(router.state.location.pathname).toBe("/sessions"));
        expect(screen.getByRole("link", { name: "Beta session" })).toHaveFocus();
      });
    });

    it("shows the columns that fit the measured width of the list", async () => {
      const observers: Array<() => void> = [];
      vi.stubGlobal(
        "ResizeObserver",
        class {
          constructor(callback: () => void) {
            observers.push(callback);
          }
          observe() {}
          unobserve() {}
          disconnect() {}
        },
      );
      const width = vi.spyOn(HTMLElement.prototype, "clientWidth", "get").mockReturnValue(1016);
      try {
        renderApp("/sessions");
        await screen.findByRole("table");
        act(() => observers.forEach((callback) => callback()));
        await waitFor(() =>
          expect(columnNames()).toEqual([
            "Source",
            "Title",
            "Project",
            "Last active",
            "Started",
            "Duration",
            "Models",
            "Tokens",
            "Tools",
          ]),
        );

        width.mockReturnValue(1656);
        act(() => observers.forEach((callback) => callback()));
        await waitFor(() => expect(columnNames()).toHaveLength(13));
      } finally {
        width.mockRestore();
        vi.unstubAllGlobals();
      }
    });

    it("slides the panel in, and not under reduced motion", async () => {
      const original = window.matchMedia;
      const stub = (reduce: boolean) => {
        window.matchMedia = ((query: string) => ({
          matches: reduce && query.includes("prefers-reduced-motion"),
          media: query,
          addEventListener: () => undefined,
          removeEventListener: () => undefined,
        })) as unknown as typeof window.matchMedia;
      };
      try {
        stub(false);
        const first = renderApp("/sessions/a");
        expect(await screen.findByRole("complementary", { name: "Session detail" })).toHaveClass("si-panel-in");
        first.unmount();

        stub(true);
        renderApp("/sessions/a");
        expect(await screen.findByRole("complementary", { name: "Session detail" })).not.toHaveClass("si-panel-in");
      } finally {
        window.matchMedia = original;
      }
    });

    it("shows the detail error inline with Try again, and leaves the list working", async () => {
      const user = userEvent.setup();
      get.mockRejectedValueOnce(new Error("detail backend down"));
      renderApp("/sessions/a");

      expect(await screen.findByText("detail backend down")).toBeInTheDocument();
      expect(screen.getByRole("table")).toBeInTheDocument();
      await user.click(screen.getByRole("button", { name: "Try again" }));
      expect(await screen.findByRole("heading", { name: "a detail title" })).toBeInTheDocument();
    });
  });
});
