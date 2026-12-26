import { QueryClient } from "@tanstack/react-query";
import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import { makeDetail } from "@/common/testSetup/fixtures";
import { renderApp } from "@/common/testSetup/renderHelpers";
import { continueApi } from "@/features/continue/api/continueApi";
import { reportsApi } from "@/features/reports/api/reportsApi";
import { sessionsApi } from "@/features/sessions/api/sessionsApi";
import { ApiError } from "@/infrastructure/api";

vi.mock("@/features/sessions/api/sessionsApi", () => ({ sessionsApi: { list: vi.fn(), get: vi.fn() } }));
vi.mock("@/features/continue/api/continueApi", () => ({ continueApi: { start: vi.fn(), openInDesktop: vi.fn() } }));
vi.mock("@/features/reports/api/reportsApi", () => ({
  reportsApi: { list: vi.fn(), create: vi.fn(), cancel: vi.fn(), content: vi.fn(), download: vi.fn() },
}));

const get = vi.mocked(sessionsApi.get);

// Warm the lazily-loaded route chunks so the first test is not racing the module transform.
beforeAll(() => Promise.all([import("./SessionDetailPage"), import("./SessionsPage")]), 30_000);

/** The detail opens in a panel with tabs; its content is on the tab that holds it. */
const openTab = async (name: string) => userEvent.setup().click(await screen.findByRole("tab", { name }));

describe("SessionDetailPage", () => {
  beforeEach(() => {
    get.mockReset();
    vi.mocked(sessionsApi.list).mockResolvedValue({ items: [], page: 1, pageSize: 25, totalCount: 0, totalPages: 0 });
    vi.mocked(reportsApi.list).mockResolvedValue([]);
  });

  it("renders the header and KPI cards including cost and code changes", async () => {
    get.mockResolvedValue(makeDetail());
    renderApp("/sessions/s-1");

    expect(await screen.findByRole("heading", { name: "Fix the scheduler" })).toBeInTheDocument();
    const kpis = screen.getByLabelText("Key metrics");
    expect(kpis).toHaveTextContent("Total tokens");
    expect(kpis).toHaveTextContent("1.2M");
    expect(kpis).toHaveTextContent("2 failed (4.8%)");
    expect(kpis).toHaveTextContent("Premium requests");
    expect(kpis).toHaveTextContent("+120");
    expect(kpis).toHaveTextContent("4 files modified");

    await openTab("Usage");
    expect(await screen.findByRole("img", { name: /^Token breakdown\./ })).toBeInTheDocument();
  });

  it("puts the two ways to continue a Claude session first, then the skill opportunities", async () => {
    get.mockResolvedValue(makeDetail({ source: "claude" }));
    renderApp("/sessions/s-1");

    const cli = await screen.findByRole("button", { name: "Continue in CLI" });
    const desktop = screen.getByRole("button", { name: "Open in Desktop" });
    const skills = screen.getByRole("link", { name: "Find skill opportunities" });
    expect(cli.compareDocumentPosition(desktop)).toBe(Node.DOCUMENT_POSITION_FOLLOWING);
    expect(desktop.compareDocumentPosition(skills)).toBe(Node.DOCUMENT_POSITION_FOLLOWING);
  });

  it("does not offer the Claude desktop app for a Copilot session", async () => {
    get.mockResolvedValue(makeDetail({ source: "copilot" }));
    renderApp("/sessions/s-1");

    expect(await screen.findByRole("button", { name: "Continue in CLI" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Open in Desktop" })).not.toBeInTheDocument();
  });

  describe.each([
    ["Open in Desktop", "openInDesktop", "Could not open the session in Claude Desktop"],
    ["Continue in CLI", "start", "Could not open the terminal"],
  ] as const)("%s, after switching to a session that is still cached", (name, method, failureTitle) => {
    const request = vi.mocked(continueApi[method]);
    const button = () => screen.getByRole("button", { name });
    const heading = (title: string) => screen.findByRole("heading", { name: title });

    /** Visits B, then A, so that going back to B renders it from the cache, without a skeleton in between. */
    const openAWithBCached = async () => {
      request.mockReset();
      get.mockImplementation((id) =>
        Promise.resolve(makeDetail({ id, title: id === "s-1" ? "Session A" : "Session B", source: "claude" })),
      );
      // The shared test client drops a session as soon as it is left (gcTime 0); this one keeps it.
      const client = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } });
      const { router } = renderApp("/sessions/s-2", client);
      const show = (sessionId: string) =>
        act(() => router.navigate({ to: "/sessions/$sessionId", params: { sessionId } }));
      await heading("Session B");
      await show("s-1");
      await heading("Session A");
      return async () => {
        await show("s-2");
        await heading("Session B");
      };
    };

    it("does not show the other session's failure", async () => {
      const showB = await openAWithBCached();
      request.mockRejectedValue(new ApiError("too old", 422, "Unprocessable", "too old", null));
      await userEvent.setup().click(button());
      expect(await screen.findByText(failureTitle)).toBeInTheDocument();

      await showB();

      expect(screen.queryByText(failureTitle)).not.toBeInTheDocument();
      expect(screen.queryByRole("button", { name: "Try again" })).not.toBeInTheDocument();
      expect(button()).not.toHaveClass("si-shake");
    });

    it("is not busy with the other session's request, and a click sends this session once", async () => {
      const user = userEvent.setup();
      const showB = await openAWithBCached();
      request.mockReturnValue(new Promise<never>(() => {}));
      await user.click(button());
      await waitFor(() => expect(button()).toHaveAttribute("aria-busy", "true"));

      await showB();

      expect(button()).not.toHaveAttribute("aria-busy");
      await user.click(button());
      expect(request.mock.calls).toEqual([
        ["s-1", false],
        ["s-2", false],
      ]);
    });
  });

  it("shows the recap banner with its timestamp", async () => {
    get.mockResolvedValue(makeDetail({ recap: "We are fixing the scheduler.", recapAt: "2026-01-10T10:05:00Z" }));
    renderApp("/sessions/s-1");

    await screen.findByRole("heading", { name: "Fix the scheduler" });
    const banner = screen.getByRole("alert");
    expect(banner).toHaveTextContent("Recap");
    expect(banner).toHaveTextContent("We are fixing the scheduler.");
    expect(banner).toHaveTextContent("2026");
  });

  it("shows version changes and missing evidence without using the installed plugin version", async () => {
    get.mockResolvedValue(
      makeDetail({
        harness: {
          observations: [
            {
              at: "2026-11-04T08:00:00Z",
              kind: "activation",
              version: "0.26.0",
              evidence: "hookPath",
              cliVersion: "2.1.302",
            },
            {
              at: "2026-11-04T08:01:00Z",
              kind: "activation",
              version: "0.26.1",
              evidence: "hookPath",
              cliVersion: "2.1.302",
            },
            { at: null, kind: "activation", version: null, evidence: "unknown", cliVersion: null },
          ],
          activity: [],
        },
      }),
    );
    renderApp("/sessions/s-1");

    await openTab("Harness");
    expect(await screen.findByText("MSDC harness evidence")).toBeInTheDocument();
    expect(screen.getByText("0.26.0")).toBeInTheDocument();
    expect(screen.getByText("0.26.1")).toBeInTheDocument();
    expect(screen.getByText("Unknown version")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Close the panel" })).toBeInTheDocument();
  });

  it("labels contract evidence as the version line printed by the plugin", async () => {
    get.mockResolvedValue(
      makeDetail({
        harness: {
          observations: [
            {
              at: "2026-11-04T08:00:00Z",
              kind: "activation",
              version: "0.34.1",
              evidence: "contract",
              cliVersion: null,
            },
          ],
          activity: [],
        },
      }),
    );
    renderApp("/sessions/s-1");

    await openTab("Harness");
    expect(await screen.findByText(/Version line printed by the plugin/)).toBeInTheDocument();
    expect(screen.getByText("0.34.1")).toBeInTheDocument();
  });

  it("shows the recap banner without a timestamp when none is known", async () => {
    get.mockResolvedValue(makeDetail({ recap: "We are fixing the scheduler.", recapAt: null }));
    renderApp("/sessions/s-1");

    await screen.findByRole("heading", { name: "Fix the scheduler" });
    const banner = screen.getByRole("alert");
    expect(banner).toHaveTextContent("We are fixing the scheduler.");
    expect(banner).not.toHaveTextContent("2026");
  });

  it("hides the recap banner when there is no recap", async () => {
    get.mockResolvedValue(makeDetail({ recap: null, recapAt: null }));
    renderApp("/sessions/s-1");

    await screen.findByRole("heading", { name: "Fix the scheduler" });
    expect(screen.queryByText("Recap")).not.toBeInTheDocument();
  });

  it("shows 'Not recorded' for API time when requests exist but no duration was recorded", async () => {
    get.mockResolvedValue(makeDetail({ api: { requestCount: 5, totalApiDurationMs: 0 } }));
    renderApp("/sessions/s-1");

    await screen.findByRole("heading", { name: "Fix the scheduler" });
    const kpis = screen.getByLabelText("Key metrics");
    expect(kpis).toHaveTextContent("Not recorded");
    expect(kpis).not.toHaveTextContent("0 ms");
    expect(kpis).toHaveTextContent("5 requests");
  });

  it("shows premium cost in AIU converted from nano AIU", async () => {
    get.mockResolvedValue(makeDetail({ cost: { premiumRequests: 7, nanoAiu: 2_143_600_000_000 } }));
    renderApp("/sessions/s-1");

    await screen.findByRole("heading", { name: "Fix the scheduler" });
    expect(screen.getByLabelText("Key metrics")).toHaveTextContent("2,143.6 AIU");
  });

  it("hides cost and code-change KPIs when null and explains why in an alert", async () => {
    get.mockResolvedValue(
      makeDetail({ cost: null, codeChanges: null, notes: ["Premium requests are not available for this CLI."] }),
    );
    renderApp("/sessions/s-1");

    await screen.findByRole("heading", { name: "Fix the scheduler" });
    const kpis = screen.getByLabelText("Key metrics");
    expect(kpis).not.toHaveTextContent("Premium requests");
    expect(kpis).not.toHaveTextContent("Lines changed");
    expect(screen.getByText("Not available for this CLI")).toBeInTheDocument();
    expect(screen.getByText("Premium requests are not available for this CLI.")).toBeInTheDocument();
  });

  it("shows empty-state placeholders for empty sections", async () => {
    get.mockResolvedValue(
      makeDetail({
        toolCalls: { total: 0, succeeded: 0, failed: 0, byTool: [] },
        hooks: { total: 0, failed: 0, byType: [] },
        guards: { total: 0, blockedHooks: 0, permissionDenials: 0, hookFailures: 0, items: [] },
        subagents: { total: 0, byType: [] },
        timeline: [],
      }),
    );
    renderApp("/sessions/s-1");

    await openTab("Usage");
    expect(await screen.findByText("No hooks ran in this session.")).toBeInTheDocument();
    expect(screen.getByText("No guards triggered in this session.")).toBeInTheDocument();
    expect(screen.getByText("No subagents were used.")).toBeInTheDocument();
    expect(screen.getByText("No timeline available.")).toBeInTheDocument();
  });

  it("ranks the Skills and Subagents cards by count and names them for assistive tech", async () => {
    get.mockResolvedValue(
      makeDetail({
        skills: [
          { name: "b", count: 1 },
          { name: "a", count: 3 },
        ],
        subagents: {
          total: 3,
          byType: [
            { name: "task", count: 1 },
            { name: "explore", count: 2 },
          ],
        },
      }),
    );
    renderApp("/sessions/s-1");

    await openTab("Usage");
    expect(await screen.findByRole("img", { name: "Skills. a 3, b 1" })).toBeInTheDocument();
    expect(screen.getByRole("img", { name: "Subagents. explore 2, task 1" })).toBeInTheDocument();
  });

  it("formats a count above 999 in the Skills card", async () => {
    get.mockResolvedValue(makeDetail({ skills: [{ name: "big", count: 12_345 }] }));
    renderApp("/sessions/s-1");

    await openTab("Usage");
    expect(await screen.findByRole("img", { name: "Skills. big 12,345" })).toBeInTheDocument();
  });

  describe("assistant turns", () => {
    const turnsOf = (assistant: number, subagentAssistant: number | null) => ({
      turns: { user: 3, assistant, interruptions: 1, subagentAssistant },
    });
    const overviewCard = () =>
      within(screen.getByLabelText("Key metrics")).queryByText("Assistant turns")?.closest('[data-slot="card"]');
    /** Waits for the Usage tab (its Subagents card), then looks the card up without throwing when it is missing. */
    const usageCard = async (name: string | RegExp) => {
      await openTab("Usage");
      await screen.findByRole("img", { name: /^Subagents\./ });
      return screen.queryByRole("img", { name });
    };

    it.each([
      [19, "Assistant turns31main agent · 19 more by subagents"],
      [0, "Assistant turns31main agent · no subagent turns"],
      [null, "Assistant turns31main agent · subagent turns not available"],
    ])("shows the Overview KPI for %s subagent turns", async (subagentAssistant, expected) => {
      get.mockResolvedValue(makeDetail(turnsOf(31, subagentAssistant)));
      renderApp("/sessions/s-1");

      await screen.findByRole("heading", { name: "Fix the scheduler" });
      expect(overviewCard()?.textContent).toBe(expected);
    });

    it("places the Overview KPI directly after Subagents", async () => {
      get.mockResolvedValue(makeDetail(turnsOf(31, 19)));
      renderApp("/sessions/s-1");

      await screen.findByRole("heading", { name: "Fix the scheduler" });
      const labels = [...screen.getByLabelText("Key metrics").querySelectorAll("dt")].map((dt) => dt.textContent);
      const at = labels.indexOf("Subagents");
      expect(labels.slice(at, at + 3)).toEqual(["Subagents", "Assistant turns", "Permission denials"]);
    });

    it.each([
      [31, 19, "Assistant turns. Main agent 31, Subagents 19"],
      [24, 0, "Assistant turns. Main agent 24, Subagents 0"],
      [24, null, "Assistant turns. Main agent 24, Subagents not available"],
      [0, null, "Assistant turns. Main agent 0, Subagents not available"],
    ])("shows the Usage card for %s main and %s subagent turns", async (assistant, subagentAssistant, name) => {
      get.mockResolvedValue(makeDetail(turnsOf(assistant, subagentAssistant)));
      renderApp("/sessions/s-1");

      const card = await usageCard(name);
      expect(card).toBeInTheDocument();
      expect(screen.queryByText("Assistant turns by main agent and subagents")).toBeInTheDocument();
      expect(within(card as HTMLElement).getAllByRole("listitem")).toHaveLength(2);
      expect(screen.queryByText("No assistant turns were recorded.")).not.toBeInTheDocument();
    });

    it("shows a missing subagent count as Not available on its own row", async () => {
      get.mockResolvedValue(makeDetail(turnsOf(24, null)));
      renderApp("/sessions/s-1");

      const card = await usageCard("Assistant turns. Main agent 24, Subagents not available");
      expect(card).toBeInTheDocument();
      const rows = within(card as HTMLElement).getAllByRole("listitem");
      expect(rows[1].textContent).toBe("SubagentsNot available");
    });

    it("shows the empty state when both counts are 0", async () => {
      get.mockResolvedValue(makeDetail(turnsOf(0, 0)));
      renderApp("/sessions/s-1");

      const card = await usageCard(/^Assistant turns\./);
      expect(screen.queryByText("No assistant turns were recorded.")).toBeInTheDocument();
      expect(card).not.toBeInTheDocument();
    });

    it("places the Usage card directly before the Subagents card", async () => {
      get.mockResolvedValue(makeDetail(turnsOf(31, 19)));
      renderApp("/sessions/s-1");

      await usageCard(/^Assistant turns\./);
      const names = screen.getAllByRole("img").map((el) => el.getAttribute("aria-label"));
      const at = names.findIndex((name) => name?.startsWith("Assistant turns."));
      expect(at).toBeGreaterThanOrEqual(0);
      expect(names[at + 1]).toMatch(/^Subagents\./);
    });

    it("reads the same two fields on the Overview and Usage tabs", async () => {
      get.mockResolvedValue(makeDetail(turnsOf(31, 19)));
      renderApp("/sessions/s-1");

      await screen.findByRole("heading", { name: "Fix the scheduler" });
      expect(overviewCard()?.textContent).toBe("Assistant turns31main agent · 19 more by subagents");
      expect(await usageCard("Assistant turns. Main agent 31, Subagents 19")).toBeInTheDocument();
    });
  });

  it("shows a friendly not-found page on 404", async () => {
    get.mockRejectedValue(new ApiError("nope", 404, "Not Found", null));
    const { router } = renderApp("/sessions/missing");

    expect(await screen.findByRole("heading", { name: "Session not found" })).toBeInTheDocument();
    await userEvent.setup().click(screen.getByRole("button", { name: "Back to sessions" }));
    await waitFor(() => expect(router.state.location.pathname).toBe("/sessions"));
  });
});
