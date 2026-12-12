import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import { makeDetail } from "@/common/testSetup/fixtures";
import { renderApp } from "@/common/testSetup/renderHelpers";
import { reportsApi } from "@/features/reports/api/reportsApi";
import { sessionsApi } from "@/features/sessions/api/sessionsApi";
import { ApiError } from "@/infrastructure/api";

vi.mock("@/features/sessions/api/sessionsApi", () => ({ sessionsApi: { list: vi.fn(), get: vi.fn() } }));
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

  it("shows a friendly not-found page on 404", async () => {
    get.mockRejectedValue(new ApiError("nope", 404, "Not Found", null));
    const { router } = renderApp("/sessions/missing");

    expect(await screen.findByRole("heading", { name: "Session not found" })).toBeInTheDocument();
    await userEvent.setup().click(screen.getByRole("button", { name: "Back to sessions" }));
    await waitFor(() => expect(router.state.location.pathname).toBe("/sessions"));
  });
});
