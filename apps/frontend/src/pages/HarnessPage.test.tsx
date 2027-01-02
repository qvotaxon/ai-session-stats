import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { renderApp } from "@/common/testSetup/renderHelpers";
import { appUpdateApi } from "@/features/app-update/api";
import { overviewApi, type Overview } from "@/features/overview/api";

vi.spyOn(appUpdateApi, "get");
vi.spyOn(overviewApi, "get");
vi.spyOn(overviewApi, "installations");
vi.spyOn(overviewApi, "updates");
vi.spyOn(overviewApi, "claudeAllowance");
vi.spyOn(overviewApi, "claudeStatusLine");

const version = (overrides: Partial<Overview["harnessVersions"][number]>): Overview["harnessVersions"][number] => ({
  source: "claude",
  version: "1.0.0",
  cliVersion: "2.0.0",
  sessions: 3,
  directInvocations: 0,
  activations: 0,
  contractActivations: 0,
  hookPathActivations: 0,
  toolCalls: 10,
  toolFailures: 1,
  hooks: 0,
  hookFailures: 0,
  sessionIds: [],
  ...overrides,
});

const overview = (): Overview => ({
  generatedAt: "2026-11-12T10:00:00Z",
  totalSessions: 10,
  recentlyActiveSessions: 2,
  previousWeekActiveSessions: 1,
  totalTokens: 1000,
  toolCalls: 20,
  toolFailures: 1,
  hooks: 0,
  hookFailures: 0,
  sessionsWithVersionEvidence: 7,
  attributedHealthEvents: 20,
  totalHealthEvents: 20,
  recentSessions: [],
  harnessVersions: [
    version({ version: "1.0.0", activations: 5, contractActivations: 3, hookPathActivations: 2 }),
    version({ source: "copilot", version: "2.0.0", activations: 4, contractActivations: 4, directInvocations: 3 }),
  ],
});

describe("Harness page", () => {
  beforeEach(() => {
    vi.mocked(appUpdateApi.get).mockReset().mockRejectedValue(new Error("down"));
    vi.mocked(overviewApi.get).mockReset().mockResolvedValue(overview());
    vi.mocked(overviewApi.installations).mockReset().mockResolvedValue([]);
    vi.mocked(overviewApi.updates).mockReset().mockResolvedValue([]);
    vi.mocked(overviewApi.claudeStatusLine).mockReset().mockResolvedValue({ status: "ok", message: null });
    vi.mocked(overviewApi.claudeAllowance)
      .mockReset()
      .mockResolvedValue({ status: "unavailable", updatedAt: null, fiveHour: null, sevenDay: null, message: null });
  });

  const page = async () => {
    renderApp("/harness");
    return screen.findByRole("table");
  };

  it("names the column Usage and shows starts, inferred starts and skill calls", async () => {
    const table = await page();
    expect(within(table).getByRole("columnheader", { name: /^Usage/ })).toBeInTheDocument();
    expect(screen.queryByText("Evidence records")).not.toBeInTheDocument();
    expect(within(table).getByText("5 starts (2 inferred)")).toBeInTheDocument();
    expect(within(table).getByText("4 starts, 3 skill calls")).toBeInTheDocument();
  });

  it("opens one info dialog at a time: the card's has the callout, the Usage one has none", async () => {
    const user = userEvent.setup();
    await page();

    await user.click(screen.getByRole("button", { name: "About version evidence and session health" }));
    const card = await screen.findByRole("dialog", { name: "Version evidence and session health" });
    expect(within(card).getByRole("note")).toHaveTextContent("not whether a harness version makes you more effective");
    expect(screen.getAllByRole("dialog")).toHaveLength(1);
    await user.click(within(card).getAllByRole("button", { name: "Close" }).at(-1)!);
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "About usage" }));
    const usage = await screen.findByRole("dialog", { name: "Usage" });
    expect(within(usage).queryByRole("note")).not.toBeInTheDocument();
    expect(screen.getAllByRole("dialog")).toHaveLength(1);
  });

  it.each([
    ["session evidence", "Session evidence", () => screen.getByText(/^Session evidence:/)],
    ["health-event attribution", "Health-event attribution", () => screen.getByText(/^Health-event attribution:/)],
    ["hook failures", "Hook failures", () => screen.getByText(/^Hooks, all indexed history:/).parentElement!],
    ["sessions per version", "Sessions per version", () => screen.getByRole("columnheader", { name: /^Sessions/ })],
  ])("opens the %s dialog from the button beside its figure", async (label, title, place) => {
    const user = userEvent.setup();
    await page();

    await user.click(within(place()).getByRole("button", { name: `About ${label}` }));
    expect(await screen.findByRole("dialog", { name: title })).toBeInTheDocument();
    expect(screen.getAllByRole("button", { name: `About ${label}`, hidden: true })).toHaveLength(1);
  });

  it("puts no info button in the per-version failure column headers", async () => {
    const table = await page();
    for (const name of ["Tool failures", "Hook failures"]) {
      const header = within(table).getByRole("columnheader", { name });
      expect(within(header).queryByRole("button")).not.toBeInTheDocument();
    }
  });

  it("no longer carries the attribution footnotes, and keeps the thresholds and effectiveness paragraphs", async () => {
    await page();
    expect(screen.queryByText(/Claude attribution/i)).not.toBeInTheDocument();
    expect(screen.queryByText(/version window/i)).not.toBeInTheDocument();
    expect(screen.getByText(/A failure rate is marked from/)).toBeInTheDocument();
    expect(screen.getByText(/not measured plugin-component effectiveness/)).toBeInTheDocument();
  });

  it("says below the table that a blocking Claude hook does not count as failed", async () => {
    await page();
    expect(
      screen.getByText(
        /A Claude hook that is recorded as blocking an action or stopping the turn does not count as a failed hook run\./,
      ),
    ).toBeInTheDocument();
  });
});
