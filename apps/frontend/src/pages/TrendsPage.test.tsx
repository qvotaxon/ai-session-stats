import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { renderApp } from "@/common/testSetup/renderHelpers";
import { trendsApi } from "@/features/trends/api";
import { answer, PROJECT_ID } from "@/features/trends/testData";

// The first load of a lazy page in a full parallel run can take longer than the 5 s default.
const SLOW_LOAD_MS = 20_000;
const SLOW_TEST_MS = 30_000;

const card = async (name: string) =>
  (await screen.findByRole("heading", { level: 2, name }, { timeout: SLOW_LOAD_MS })).closest<HTMLElement>(
    '[data-slot="trend-card"]',
  )!;

const radio = (group: string, name: string) =>
  within(screen.getByRole("radiogroup", { name: group })).getByRole("radio", { name });

beforeEach(() => {
  // The names card asks for itself; without an answer it stays loading and the other cards do not wait for it.
  vi.spyOn(trendsApi, "names").mockImplementation(() => new Promise(() => {}));
});

afterEach(() => {
  vi.restoreAllMocks();
});

describe("Trends page", { timeout: SLOW_TEST_MS }, () => {
  it("route_WithFigures_ShowsTheCardsUnderTheSidebarEntry", async () => {
    vi.spyOn(trendsApi, "get").mockResolvedValue(answer());
    renderApp("/trends");

    expect(await card("Sessions")).toBeInTheDocument();
    expect(screen.getByRole("heading", { level: 1, name: "Trends" })).toBeInTheDocument();
    expect(document.querySelectorAll('[data-slot="trend-card"]')).toHaveLength(6);
    const nav = screen.getByRole("navigation", { name: "Main navigation" });
    expect(within(nav).getByRole("link", { name: "Trends" })).toHaveAttribute("aria-current", "page");
  });

  it("route_NothingStored_ShowsTheEmptyState", async () => {
    vi.spyOn(trendsApi, "get").mockResolvedValue(
      answer({ projects: [], sessionsWithoutProjectName: [], sources: [], heldSessions: 0 }),
    );
    renderApp("/trends");

    expect(await screen.findByText("No figures yet.", {}, { timeout: SLOW_LOAD_MS })).toBeInTheDocument();
    expect(document.querySelector('[data-slot="trend-card"]')).toBeNull();
  });

  it.each(["declined", "record-missing", "record-unreadable"] as const)(
    "route_History_%s_LinksToTheUsageHistoryCardOfSettings",
    async (usageHistory) => {
      vi.spyOn(trendsApi, "get").mockResolvedValue(answer({ usageHistory }));
      renderApp("/trends");

      const link = await screen.findByRole("link", { name: "Open Settings" }, { timeout: SLOW_LOAD_MS });

      expect(link).toHaveAttribute("href", "/settings#usage-history");
    },
  );

  it("url_WithFilters_SetsTheFiltersAndTheRequest", async () => {
    const get = vi.spyOn(trendsApi, "get").mockResolvedValue(answer());
    renderApp(`/trends?source=copilot&range=all&project=${PROJECT_ID}`);

    await card("Sessions");

    expect(radio("Source", "Copilot")).toBeChecked();
    expect(radio("Range", "All")).toBeChecked();
    expect(screen.getByRole("combobox", { name: "Project" })).toHaveTextContent("checkout-service");
    expect(get.mock.calls.at(-1)?.[0]).toEqual({ project: PROJECT_ID });
  });

  it("filterChange_ThenBack_KeepsTheFiltersInTheUrl", async () => {
    vi.spyOn(trendsApi, "get").mockResolvedValue(answer());
    const { router } = renderApp("/trends");
    const user = userEvent.setup();
    await card("Sessions");

    await user.click(radio("Source", "Claude"));
    await waitFor(() => expect(router.state.location.search).toMatchObject({ source: "claude", range: "12w" }));
    await user.click(radio("Range", "4 weeks"));
    await waitFor(() => expect(router.state.location.search).toMatchObject({ source: "claude", range: "4w" }));

    act(() => router.history.back());

    await waitFor(() => expect(radio("Range", "12 weeks")).toBeChecked());
    expect(radio("Source", "Claude")).toBeChecked();
    expect(router.state.location.search).toMatchObject({ source: "claude", range: "12w" });
  });

  it("goShortcut_GThenT_OpensTrendsAndKeepsTheTheme", async () => {
    vi.spyOn(trendsApi, "get").mockResolvedValue(answer());
    const { router } = renderApp("/changelog");
    const user = userEvent.setup();
    await screen.findByRole("heading", { name: "Changelog" }, { timeout: SLOW_LOAD_MS });
    const dark = document.documentElement.classList.contains("dark");

    await user.keyboard("gt");

    await waitFor(() => expect(router.state.location.pathname).toBe("/trends"));
    expect(document.documentElement.classList.contains("dark")).toBe(dark);
  });
});
