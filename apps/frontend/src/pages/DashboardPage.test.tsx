import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { makeSummary } from "@/common/testSetup/fixtures";
import { renderApp } from "@/common/testSetup/renderHelpers";
import { overviewApi, type Overview } from "@/features/overview/api";

vi.spyOn(overviewApi, "get");
vi.spyOn(overviewApi, "installations");
vi.spyOn(overviewApi, "updates");
vi.spyOn(overviewApi, "claudeAllowance");

const overview = (): Overview => ({
  generatedAt: "2026-11-12T10:00:00Z",
  totalSessions: 110,
  recentlyActiveSessions: 8,
  totalTokens: 2_000_000,
  toolCalls: 400,
  toolFailures: 12,
  hooks: 50,
  hookFailures: 3,
  sessionsWithVersionEvidence: 2,
  attributedHealthEvents: 10,
  totalHealthEvents: 450,
  recentSessions: [makeSummary()],
  harnessVersions: [
    {
      source: "claude",
      version: "0.26.1",
      cliVersion: "2.1.302",
      sessions: 1,
      directInvocations: 0,
      activations: 2,
      toolCalls: 10,
      toolFailures: 1,
      hooks: 0,
      hookFailures: 0,
      sessionIds: ["s-1"],
    },
  ],
});

describe("Home and harness", () => {
  beforeEach(() => {
    vi.mocked(overviewApi.get).mockReset().mockResolvedValue(overview());
    vi.mocked(overviewApi.installations)
      .mockReset()
      .mockResolvedValue([
        {
          source: "claude",
          status: "installed",
          checkedAt: "2026-11-12T10:00:00Z",
          installations: [{ version: "0.26.1", enabled: true, scope: "user" }],
          error: null,
        },
      ]);
    vi.mocked(overviewApi.updates).mockReset().mockResolvedValue([]);
    vi.mocked(overviewApi.claudeAllowance).mockReset().mockResolvedValue({
      status: "unavailable",
      updatedAt: null,
      fiveHour: null,
      sevenDay: null,
      message: "Connect Claude Code's status line to provide subscription usage limits.",
    });
  });

  it("uses the root for Home, labels the basis of every figure, and links to sessions", async () => {
    renderApp("/");
    expect(await screen.findByRole("heading", { name: "Home" })).toBeInTheDocument();
    expect(await screen.findByRole("link", { name: "Fix the scheduler" })).toHaveAttribute("href", "/sessions/s-1");
    const sessionsTotal = screen.getByText("Sessions indexed").parentElement!;
    expect(within(sessionsTotal).getByText("110")).toBeInTheDocument();
    expect(within(sessionsTotal).getByText("all indexed history")).toBeInTheDocument();
    const failures = screen.getByText("Tool failures").parentElement!;
    expect(within(failures).getByText("12")).toBeInTheDocument();
    expect(within(failures).getByText(/of 400 tool calls/)).toBeInTheDocument();
    expect(within(screen.getByText("Tokens recorded").parentElement!).getByText("2M")).toBeInTheDocument();
    expect(await screen.findByText(/Connect Claude Code's status line/)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /all sessions/i })).toHaveAttribute(
      "href",
      expect.stringContaining("/sessions"),
    );
  });

  it("does not repeat the harness figures and plugin inventory that live on the Harness page", async () => {
    renderApp("/");
    await screen.findByRole("link", { name: "Fix the scheduler" });
    expect(screen.queryByText("Installed MSDC harness")).not.toBeInTheDocument();
    expect(screen.queryByText("Harness insights")).not.toBeInTheDocument();
    expect(overviewApi.installations).not.toHaveBeenCalled();
  });

  it("shows Claude subscription limits as labelled meters with the percentage as text", async () => {
    vi.mocked(overviewApi.claudeAllowance).mockResolvedValue({
      status: "available",
      updatedAt: "2026-11-12T10:00:00Z",
      fiveHour: { usedPercentage: 25, resetsAt: "2026-11-12T15:00:00Z" },
      sevenDay: { usedPercentage: 60, resetsAt: "2026-11-19T10:00:00Z" },
      message: null,
    });

    renderApp("/");

    expect(await screen.findByText("75% remaining")).toBeInTheDocument();
    expect(screen.getByText("40% remaining")).toBeInTheDocument();
    const fiveHour = screen.getByRole("meter", { name: "5-hour limit remaining" });
    expect(fiveHour).toHaveAttribute("aria-valuenow", "75");
    expect(fiveHour).toHaveAttribute("aria-valuemin", "0");
    expect(fiveHour).toHaveAttribute("aria-valuemax", "100");
    expect(screen.getByRole("meter", { name: "7-day limit remaining" })).toHaveAttribute("aria-valuenow", "40");
  });

  it("marks a stale allowance with text, not only colour", async () => {
    vi.mocked(overviewApi.claudeAllowance).mockResolvedValue({
      status: "stale",
      updatedAt: "2026-11-12T10:00:00Z",
      fiveHour: { usedPercentage: 25, resetsAt: null },
      sevenDay: null,
      message: null,
    });
    renderApp("/");
    expect(await screen.findByText("Stale")).toBeInTheDocument();
    expect(screen.getByText("Reset time not available")).toBeInTheDocument();
  });

  it("shows skeletons with a status while Home loads", async () => {
    vi.mocked(overviewApi.get).mockReturnValue(new Promise(() => undefined));
    vi.mocked(overviewApi.claudeAllowance).mockReturnValue(new Promise(() => undefined));
    renderApp("/");
    expect(await screen.findByRole("status", { name: "Loading key figures" })).toBeInTheDocument();
    expect(screen.getByRole("status", { name: "Loading recent sessions" })).toBeInTheDocument();
    expect(screen.getByRole("status", { name: "Loading Claude allowance" })).toBeInTheDocument();
    expect(screen.queryByRole("meter")).not.toBeInTheDocument();
  });

  it("announces an available plugin update in a banner that links to the Harness page", async () => {
    vi.mocked(overviewApi.updates).mockResolvedValue([
      {
        source: "claude",
        status: "checked",
        latestVersion: "0.27.0",
        available: true,
        checkedAt: "2026-11-12T10:00:00Z",
        completedAt: null,
        completionStatus: null,
        completionError: null,
        error: null,
      },
    ]);
    renderApp("/");
    const banner = await screen.findByRole("status", { name: "Plugin updates" });
    expect(within(banner).getByText("An MSDC harness update is available")).toBeInTheDocument();
    expect(within(banner).getByText(/Claude 0\.27\.0/)).toBeInTheDocument();
    expect(within(banner).getByRole("link", { name: /MSDC harness/ })).toHaveAttribute("href", "/harness");
  });

  it("shows no banner when nothing needs attention", async () => {
    renderApp("/");
    await screen.findByRole("link", { name: "Fix the scheduler" });
    expect(screen.queryByRole("status", { name: "Plugin updates" })).not.toBeInTheDocument();
  });

  it("shows unknown attribution and supporting sessions without treating missing metrics as zero failure rates", async () => {
    const user = userEvent.setup();
    renderApp("/harness");
    const table = await screen.findByRole("table");
    expect(within(table).getByText("1 / 10 (10.0%)")).toBeInTheDocument();
    expect(within(table).getByText("Not attributed")).toBeInTheDocument();
    expect(screen.getByText(/440 tool\/hook events remain unattributed/)).toBeInTheDocument();
    await user.click(within(table).getByText("View sessions"));
    expect(within(table).getByRole("link", { name: "s-1" })).toHaveAttribute("href", "/sessions/s-1");
  });

  it("shows a real empty state with how to get data", async () => {
    vi.mocked(overviewApi.get).mockResolvedValue({
      ...overview(),
      recentSessions: [],
      harnessVersions: [],
      totalSessions: 0,
      sessionsWithVersionEvidence: 0,
    });
    renderApp("/");
    expect(await screen.findByText("No sessions found")).toBeInTheDocument();
    expect(screen.getByText(/Local Claude and Copilot sessions will appear here/)).toBeInTheDocument();
  });

  it("shows inventory errors on the Harness page independently of the overview", async () => {
    vi.mocked(overviewApi.installations).mockResolvedValue([
      {
        source: "copilot",
        status: "error",
        checkedAt: "2026-11-12T10:00:00Z",
        installations: [],
        error: "Plugin listing timed out.",
      },
    ]);
    renderApp("/harness");
    expect(await screen.findByRole("alert")).toHaveTextContent("Plugin listing timed out.");
  });

  it("surfaces overview failures and supports retry", async () => {
    const user = userEvent.setup();
    vi.mocked(overviewApi.get).mockRejectedValueOnce(new Error("Overview unavailable"));
    renderApp("/");
    expect(await screen.findByText("Overview unavailable")).toBeInTheDocument();
    expect(await screen.findByText(/Connect Claude Code's status line/)).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Try again" }));
    expect(await screen.findByRole("link", { name: "Fix the scheduler" })).toBeInTheDocument();
  });
});
