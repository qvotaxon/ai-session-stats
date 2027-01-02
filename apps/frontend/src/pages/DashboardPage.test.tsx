import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { makeSummary } from "@/common/testSetup/fixtures";
import { renderApp } from "@/common/testSetup/renderHelpers";
import { PRIVACY_TEXT } from "@/components/ui/metric-info";
import { appUpdateApi, type AppUpdate } from "@/features/app-update/api";
import { overviewApi, type Overview } from "@/features/overview/api";
import { usageHistoryApi } from "@/features/usage-history/api";
import { makeConsentView } from "@/features/usage-history/testData";

vi.spyOn(appUpdateApi, "get");
vi.spyOn(overviewApi, "get");
vi.spyOn(overviewApi, "installations");
vi.spyOn(overviewApi, "updates");
vi.spyOn(overviewApi, "claudeAllowance");
vi.spyOn(overviewApi, "claudeStatusLine");

const overview = (): Overview => ({
  generatedAt: "2026-11-12T10:00:00Z",
  totalSessions: 110,
  recentlyActiveSessions: 8,
  previousWeekActiveSessions: 5,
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
      contractActivations: 1,
      hookPathActivations: 1,
      toolCalls: 10,
      toolFailures: 1,
      hooks: 0,
      hookFailures: 0,
      sessionIds: ["s-1"],
    },
  ],
});

const appUpdate = (overrides: Partial<AppUpdate> = {}): AppUpdate => ({
  currentVersion: "1.2.3",
  latestVersion: null,
  latestTag: null,
  available: false,
  error: "none",
  checkedAt: "2026-12-16T10:05:00Z",
  canUpdate: true,
  ...overrides,
});

const updateState = (overrides: Partial<Awaited<ReturnType<typeof overviewApi.updates>>[number]> = {}) => ({
  source: "claude" as const,
  status: "checked" as const,
  latestVersion: "0.27.0" as string | null,
  available: false,
  checkedAt: "2026-11-12T10:00:00Z",
  completedAt: null,
  completionStatus: null,
  completionError: null,
  error: null,
  ...overrides,
});

/**
 * jsdom has no layout, so every element measures 0 and nothing is truncated. This makes the elements whose text is in
 * `texts` wider than their box (scrollWidth 200, clientWidth 100), which is what a truncated label measures.
 */
const truncateText = (...texts: string[]) => {
  Object.defineProperty(HTMLElement.prototype, "scrollWidth", {
    configurable: true,
    get(this: HTMLElement) {
      return texts.includes(this.textContent ?? "") ? 200 : 50;
    },
  });
  Object.defineProperty(HTMLElement.prototype, "clientWidth", { configurable: true, get: () => 100 });
};

describe("Home and harness", () => {
  afterEach(() => {
    // Remove the shadowing properties so jsdom's own (always 0) measures apply again.
    Reflect.deleteProperty(HTMLElement.prototype, "scrollWidth");
    Reflect.deleteProperty(HTMLElement.prototype, "clientWidth");
  });

  beforeEach(() => {
    vi.mocked(appUpdateApi.get).mockReset().mockResolvedValue(appUpdate());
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
    vi.mocked(overviewApi.claudeStatusLine).mockReset().mockResolvedValue({ status: "ok", message: null });
    vi.mocked(overviewApi.claudeAllowance).mockReset().mockResolvedValue({
      status: "unavailable",
      updatedAt: null,
      fiveHour: null,
      sevenDay: null,
      message: "Connect Claude Code's status line to provide subscription usage limits.",
    });
  });

  it("shows an info banner with both versions when a newer Session Insights is available, linking to the Version row", async () => {
    vi.mocked(appUpdateApi.get).mockResolvedValue(
      appUpdate({ available: true, latestVersion: "1.2.4", latestTag: "v1.2.4" }),
    );
    renderApp("/");

    const banner = await screen.findByRole("status", { name: "Application update" });
    expect(within(banner).getByText("Session Insights v1.2.4 is available")).toBeInTheDocument();
    expect(within(banner).getByText(/You have 1\.2\.3/)).toBeInTheDocument();
    const link = within(banner).getByRole("link", { name: "View update" });
    expect(link).toHaveAttribute("href", "/settings#version");
  });

  it("shows no application update banner when nothing is available or the state cannot be read", async () => {
    renderApp("/");
    await screen.findByRole("heading", { name: "Home" });
    expect(screen.queryByRole("status", { name: "Application update" })).not.toBeInTheDocument();

    vi.mocked(appUpdateApi.get).mockRejectedValue(new Error("down"));
    renderApp("/");
    await screen.findAllByRole("heading", { name: "Home" });
    expect(screen.queryByRole("status", { name: "Application update" })).not.toBeInTheDocument();
  });

  it("describes Home without a claim about where analysis runs", async () => {
    renderApp("/");

    expect(await screen.findByText("What needs your attention now, and your recent work.")).toBeInTheDocument();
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

  it("compares only Sessions active, with the 7 days before as a lower bound", async () => {
    renderApp("/");
    const active = (await screen.findByText("Sessions active")).parentElement!;
    expect(within(active).getByText(/vs 5 in the 7 days before \(lower bound\)/)).toBeInTheDocument();
    for (const label of ["Sessions indexed", "Tokens recorded", "Tool failures"]) {
      expect(screen.getByText(label).parentElement!.textContent).not.toMatch(/\bvs\b/);
    }
  });

  it("agrees with the figure it shows: 4.96% is shown as 5% and warned, 4.94% is shown as 4.9% and not", async () => {
    vi.mocked(overviewApi.get).mockResolvedValue({ ...overview(), toolCalls: 10_000, toolFailures: 496 });
    const first = renderApp("/");
    const warned = (await screen.findByText("Tool failures")).parentElement!;
    expect(within(warned).getByText(/^5% of 10,000 tool calls/)).toBeInTheDocument();
    expect(within(warned).getByText("Warning: 5% or more")).toBeInTheDocument();
    first.unmount();
    vi.mocked(overviewApi.get).mockResolvedValue({ ...overview(), toolCalls: 10_000, toolFailures: 494 });
    renderApp("/");
    const plain = (await screen.findByText("Tool failures")).parentElement!;
    expect(within(plain).getByText(/^4\.9% of 10,000 tool calls/)).toBeInTheDocument();
    expect(within(plain).queryByText(/Warning/)).not.toBeInTheDocument();
  });

  it("shows the tool failure rate and no warning below 5%", async () => {
    vi.mocked(overviewApi.get).mockResolvedValue({ ...overview(), toolCalls: 903, toolFailures: 20 });
    renderApp("/");
    const failures = (await screen.findByText("Tool failures")).parentElement!;
    expect(within(failures).getByText(/2\.2% of 903 tool calls/)).toBeInTheDocument();
    expect(within(failures).queryByText(/Warning/)).not.toBeInTheDocument();
  });

  it("marks the tool failure rate with a warning badge from 5% and at least 100 calls", async () => {
    vi.mocked(overviewApi.get).mockResolvedValue({ ...overview(), toolCalls: 204, toolFailures: 11 });
    renderApp("/");
    const failures = (await screen.findByText("Tool failures")).parentElement!;
    expect(within(failures).getByText(/5\.4% of 204 tool calls/)).toBeInTheDocument();
    expect(within(failures).getByText("Warning: 5% or more").closest("[data-slot=badge]")).toHaveAttribute(
      "data-variant",
      "warning",
    );
  });

  it("stays neutral below 100 tool calls and says why", async () => {
    vi.mocked(overviewApi.get).mockResolvedValue({ ...overview(), toolCalls: 99, toolFailures: 50 });
    renderApp("/");
    const failures = (await screen.findByText("Tool failures")).parentElement!;
    expect(
      within(failures).getByText(/of 99 tool calls, all history\. Too little data: needs 100 calls/),
    ).toBeInTheDocument();
    expect(within(failures).queryByText(/Warning/)).not.toBeInTheDocument();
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

  it.each([
    [76, "24% remaining", "Low", "warning"],
    [75, "25% remaining", "Low", "warning"],
    [74, "26% remaining", null, "default"],
    [91, "9% remaining", "Very low", "destructive"],
    [90, "10% remaining", "Very low", "destructive"],
    [89, "11% remaining", "Low", "warning"],
    [75.05, "25% remaining", "Low", "warning"],
    [74.95, "25.1% remaining", null, "default"],
    [90.05, "10% remaining", "Very low", "destructive"],
    [89.95, "10.1% remaining", "Low", "warning"],
    [64.15, "35.9% remaining", null, "default"],
    [74.954, "25.1% remaining", null, "default"],
    [89.954, "10.1% remaining", "Low", "warning"],
  ] as const)(
    "colours an allowance with %s%% used only as the thresholds say, and says it in text",
    async (used, text, badge, tone) => {
      vi.mocked(overviewApi.claudeAllowance).mockResolvedValue({
        status: "available",
        updatedAt: "2026-11-12T10:00:00Z",
        fiveHour: { usedPercentage: used, resetsAt: null },
        sevenDay: null,
        message: null,
      });
      renderApp("/");
      expect(await screen.findByText(text)).toBeInTheDocument();
      const meter = screen.getByRole("meter", { name: "5-hour limit remaining" });
      expect(meter).toHaveAttribute("data-tone", tone);
      if (badge === null) {
        expect(meter).toHaveAttribute("aria-valuetext", text);
        expect(screen.queryByText("Low")).not.toBeInTheDocument();
        expect(screen.queryByText("Very low")).not.toBeInTheDocument();
      } else {
        expect(screen.getByText(badge).closest("[data-slot=badge]")).toHaveAttribute(
          "data-variant",
          tone === "destructive" ? "destructive" : "warning",
        );
        expect(meter).toHaveAttribute("aria-valuetext", `${text}, ${badge.toLowerCase()}`);
      }
    },
  );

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

  it("warns next to the allowance card when the status line integration has drifted", async () => {
    vi.mocked(overviewApi.claudeStatusLine).mockResolvedValue({
      status: "scriptChanged",
      message: "The installed status line script differs from the one that shipped.",
    });
    renderApp("/");
    const warning = await screen.findByRole("status", { name: "Status line check" });
    expect(warning).toHaveTextContent("The Claude status line script has changed");
    expect(warning).toHaveTextContent("differs from the one that shipped");
  });

  it("shows no status line warning when all is well", async () => {
    renderApp("/");
    await screen.findByText("Claude allowance");
    await waitFor(() => expect(overviewApi.claudeStatusLine).toHaveBeenCalled());
    expect(screen.queryByRole("status", { name: "Status line check" })).not.toBeInTheDocument();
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

  it.each([
    ["Sessions active", "About sessions active"],
    ["Sessions indexed", "About sessions indexed"],
    ["Tokens recorded", "About tokens recorded"],
    ["Tool failures", "About tool failures"],
  ])("opens the %s info dialog from its tile", async (label, buttonName) => {
    const user = userEvent.setup();
    renderApp("/");
    const tile = (await screen.findByText(label)).parentElement!;

    await user.click(within(tile).getByRole("button", { name: buttonName }));

    expect(await screen.findByRole("dialog", { name: label })).toBeInTheDocument();
  });

  it("opens the Claude allowance info dialog from the card title, with the status line privacy sentence", async () => {
    const user = userEvent.setup();
    renderApp("/");
    const title = await screen.findByText("Claude allowance", { selector: "[data-slot=card-title]" });

    await user.click(within(title).getByRole("button", { name: "About Claude allowance" }));

    const dialog = await screen.findByRole("dialog", { name: "Claude allowance" });
    expect(within(dialog).getByText(PRIVACY_TEXT["claude-status-line"])).toBeInTheDocument();
    expect(within(dialog).queryByText(PRIVACY_TEXT.transcripts)).not.toBeInTheDocument();
  });

  it.each([
    ["unavailable", "Allowance not available", () => undefined],
    [
      "stale",
      "Stale",
      () =>
        vi.mocked(overviewApi.claudeAllowance).mockResolvedValue({
          status: "stale",
          updatedAt: "2026-11-12T10:00:00Z",
          fiveHour: { usedPercentage: 25, resetsAt: null },
          sevenDay: null,
          message: null,
        }),
    ],
    [
      "a failed request",
      "Could not load Claude allowance",
      () => vi.mocked(overviewApi.claudeAllowance).mockRejectedValue(new Error("down")),
    ],
  ])("keeps the Claude allowance info button when the card shows %s", async (_state, shown, arrange) => {
    arrange();
    renderApp("/");
    await screen.findByText(shown);

    const title = screen.getByText("Claude allowance", { selector: "[data-slot=card-title]" });

    expect(within(title).getByRole("button", { name: "About Claude allowance" })).toBeInTheDocument();
  });

  it.each([
    ["sessions", "Fix the scheduler", [makeSummary()]],
    ["no sessions", "No sessions found", []],
  ])(
    "opens the Recently active sessions info dialog from the card title with %s",
    async (_state, shown, recentSessions) => {
      vi.mocked(overviewApi.get).mockResolvedValue({ ...overview(), recentSessions });
      const user = userEvent.setup();
      renderApp("/");
      await screen.findByText(shown);
      const title = screen.getByText("Recently active sessions", { selector: "[data-slot=card-title]" });

      await user.click(within(title).getByRole("button", { name: "About recently active sessions" }));

      expect(await screen.findByRole("dialog", { name: "Recently active sessions" })).toBeInTheDocument();
    },
  );

  it("announces an available plugin update in a banner that links to the Harness page", async () => {
    vi.mocked(overviewApi.updates).mockResolvedValue([updateState({ available: true })]);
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

  it("shows no banner when the plugins are checked and up to date", async () => {
    vi.mocked(overviewApi.updates).mockResolvedValue([updateState({ available: false })]);
    renderApp("/");
    await screen.findByRole("link", { name: "Fix the scheduler" });
    await waitFor(() => expect(overviewApi.updates).toHaveBeenCalled());
    expect(screen.queryByRole("status", { name: "Plugin updates" })).not.toBeInTheDocument();
  });

  it("removes the banner once the update is no longer available", async () => {
    vi.mocked(overviewApi.updates)
      .mockResolvedValueOnce([updateState({ available: true })])
      .mockResolvedValue([updateState({ available: false })]);
    renderApp("/");
    expect(await screen.findByRole("status", { name: "Plugin updates" })).toBeInTheDocument();
    await waitFor(() => expect(screen.queryByRole("status", { name: "Plugin updates" })).not.toBeInTheDocument(), {
      timeout: 6000,
    });
  });

  it("counts the updates in the banner and names each plugin", async () => {
    vi.mocked(overviewApi.updates).mockResolvedValue([
      updateState({ available: true }),
      updateState({ source: "copilot", latestVersion: "1.2.0", available: true }),
    ]);
    renderApp("/");
    const banner = await screen.findByRole("status", { name: "Plugin updates" });
    expect(within(banner).getByText("2 MSDC harness updates are available")).toBeInTheDocument();
    expect(within(banner).getByText(/Claude 0\.27\.0, Copilot 1\.2\.0/)).toBeInTheDocument();
  });

  it("leaves the version out of the banner when the latest version is not known", async () => {
    vi.mocked(overviewApi.updates).mockResolvedValue([updateState({ available: true, latestVersion: null })]);
    renderApp("/");
    const banner = await screen.findByRole("status", { name: "Plugin updates" });
    expect(banner).not.toHaveTextContent("null");
    expect(within(banner).getByText(/^Claude\. Restart the CLI after updating\.$/)).toBeInTheDocument();
  });

  it("never shows a remaining share outside 0 to 100%", async () => {
    vi.mocked(overviewApi.claudeAllowance).mockResolvedValue({
      status: "available",
      updatedAt: "2026-11-12T10:00:00Z",
      fiveHour: { usedPercentage: 105, resetsAt: null },
      sevenDay: { usedPercentage: -3, resetsAt: null },
      message: null,
    });
    renderApp("/");
    expect(await screen.findByText("0% remaining")).toBeInTheDocument();
    expect(screen.getByText("100% remaining")).toBeInTheDocument();
    expect(screen.getByRole("meter", { name: "5-hour limit remaining" })).toHaveAttribute("aria-valuenow", "0");
    expect(screen.getByRole("meter", { name: "7-day limit remaining" })).toHaveAttribute("aria-valuenow", "100");
  });

  it("marks each provider with its provider colour token, not a chart or status colour", async () => {
    vi.mocked(overviewApi.get).mockResolvedValue({
      ...overview(),
      recentSessions: [
        makeSummary({ id: "s-1", source: "copilot", title: "Copilot session" }),
        makeSummary({ id: "s-2", source: "claude", title: "Claude session" }),
      ],
    });
    renderApp("/");
    const copilotRow = (await screen.findByRole("link", { name: "Copilot session" })).closest("li")!;
    const claudeRow = screen.getByRole("link", { name: "Claude session" }).closest("li")!;
    const copilotBadge = within(copilotRow).getByText("Copilot").closest("[data-slot=badge]")!;
    const claudeBadge = within(claudeRow).getByText("Claude").closest("[data-slot=badge]")!;
    expect(copilotBadge.querySelector(".bg-provider-copilot")).not.toBeNull();
    expect(claudeBadge.querySelector(".bg-provider-claude")).not.toBeNull();
    for (const badge of [copilotBadge, claudeBadge]) {
      expect(badge.outerHTML).not.toMatch(/chart-\d|success|warning|bg-primary/);
    }
  });

  it("shows the full session title in a tooltip on hover", async () => {
    truncateText("Fix the scheduler so retries back off");
    const user = userEvent.setup();
    vi.mocked(overviewApi.get).mockResolvedValue({
      ...overview(),
      recentSessions: [makeSummary({ title: "Fix the scheduler so retries back off" })],
    });
    renderApp("/");
    const link = await screen.findByRole("link", { name: "Fix the scheduler so retries back off" });
    await user.hover(link);
    expect(await screen.findByRole("tooltip")).toHaveTextContent("Fix the scheduler so retries back off");
  });

  it("shows the full project name in a tooltip on hover", async () => {
    truncateText("checkout-service");
    const user = userEvent.setup();
    vi.mocked(overviewApi.get).mockResolvedValue({
      ...overview(),
      recentSessions: [makeSummary({ project: "checkout-service" })],
    });
    renderApp("/");
    await user.hover(await screen.findByText("checkout-service"));
    expect(await screen.findByRole("tooltip")).toHaveTextContent("checkout-service");
  });

  it("shows the full session title in a tooltip when the link takes keyboard focus", async () => {
    truncateText("Fix the scheduler so retries back off");
    vi.mocked(overviewApi.get).mockResolvedValue({
      ...overview(),
      recentSessions: [makeSummary({ title: "Fix the scheduler so retries back off" })],
    });
    renderApp("/");
    const link = await screen.findByRole("link", { name: "Fix the scheduler so retries back off" });
    act(() => link.focus());
    expect(await screen.findByRole("tooltip")).toHaveTextContent("Fix the scheduler so retries back off");
  });

  it("shows the full project name too when the link takes keyboard focus", async () => {
    truncateText("basket-api-with-a-very-long-repository-name");
    vi.mocked(overviewApi.get).mockResolvedValue({
      ...overview(),
      recentSessions: [
        makeSummary({ title: "Fix the scheduler", project: "basket-api-with-a-very-long-repository-name" }),
      ],
    });
    renderApp("/");
    const link = await screen.findByRole("link", { name: "Fix the scheduler" });
    act(() => link.focus());
    expect(await screen.findByRole("tooltip")).toHaveTextContent("basket-api-with-a-very-long-repository-name");
  });

  it("opens no tooltip on hover over a row where nothing is truncated", async () => {
    const user = userEvent.setup();
    vi.mocked(overviewApi.get).mockResolvedValue({
      ...overview(),
      recentSessions: [makeSummary({ title: "Tidy the discount rules", project: null })],
    });
    renderApp("/");
    await user.hover(await screen.findByRole("link", { name: "Tidy the discount rules" }));
    await new Promise((resolve) => setTimeout(resolve, 600));
    expect(screen.queryByRole("tooltip")).not.toBeInTheDocument();
  });

  it("opens no tooltip on keyboard focus on a row where nothing is truncated", async () => {
    vi.mocked(overviewApi.get).mockResolvedValue({
      ...overview(),
      recentSessions: [makeSummary({ title: "Tidy the discount rules", project: null })],
    });
    renderApp("/");
    const link = await screen.findByRole("link", { name: "Tidy the discount rules" });
    act(() => link.focus());
    await new Promise((resolve) => setTimeout(resolve, 600));
    expect(screen.queryByRole("tooltip")).not.toBeInTheDocument();
  });

  it("does not open the project label's own tooltip when only the title is truncated", async () => {
    truncateText("Fix the scheduler so retries back off");
    const user = userEvent.setup();
    vi.mocked(overviewApi.get).mockResolvedValue({
      ...overview(),
      recentSessions: [makeSummary({ title: "Fix the scheduler so retries back off", project: "checkout-service" })],
    });
    renderApp("/");
    await user.hover(await screen.findByText("checkout-service"));
    await new Promise((resolve) => setTimeout(resolve, 600));
    expect(screen.queryByRole("tooltip")).not.toBeInTheDocument();
  });

  it("shows unknown attribution and supporting sessions without treating missing metrics as zero failure rates", async () => {
    const user = userEvent.setup();
    renderApp("/harness");
    const table = await screen.findByRole("table");
    expect(within(table).getByText("1 / 10 (10%)")).toBeInTheDocument();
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

  it("shows the installed plugin version on the Harness page", async () => {
    renderApp("/harness");
    expect(await screen.findByText("0.26.1 (user)")).toBeInTheDocument();
  });

  it("shows the all-history hook failure total on the Harness page", async () => {
    renderApp("/harness");
    expect(await screen.findByText(/3 hook failures of 50 hook runs/)).toBeInTheDocument();
  });

  it("marks the hook total with a warning from 2% and 100 runs, and says why when it is too small", async () => {
    vi.mocked(overviewApi.get).mockResolvedValue({ ...overview(), hooks: 100, hookFailures: 2 });
    const first = renderApp("/harness");
    expect(await screen.findByText(/2 hook failures of 100 hook runs \(2%\)/)).toBeInTheDocument();
    expect(screen.getByText("Warning: 2% or more").closest("[data-slot=badge]")).toHaveAttribute(
      "data-variant",
      "warning",
    );
    first.unmount();
    vi.mocked(overviewApi.get).mockResolvedValue({ ...overview(), hooks: 99, hookFailures: 50 });
    renderApp("/harness");
    expect(await screen.findByText(/Too little data for a verdict: it needs 100 hook runs/)).toBeInTheDocument();
    expect(screen.queryByText("Warning: 2% or more")).not.toBeInTheDocument();
  });

  it("marks a version row's tool and hook failure rates by the same rules, and leaves small samples plain", async () => {
    vi.mocked(overviewApi.get).mockResolvedValue({
      ...overview(),
      harnessVersions: [
        {
          ...overview().harnessVersions[0]!,
          toolCalls: 204,
          toolFailures: 11,
          hooks: 123,
          hookFailures: 0,
        },
        {
          ...overview().harnessVersions[0]!,
          version: "0.25.0",
          toolCalls: 10,
          toolFailures: 9,
          hooks: 99,
          hookFailures: 50,
        },
      ],
    });
    renderApp("/harness");
    const table = await screen.findByRole("table");
    const warned = within(table).getByText("11 / 204 (5.4%)").closest("[data-slot=badge]")!;
    expect(warned).toHaveAttribute("data-variant", "warning");
    expect(within(table).getByText("0 / 123 (0%)").closest("[data-slot=badge]")).toBeNull();
    expect(within(table).getByText("9 / 10 (90%)").closest("[data-slot=badge]")).toBeNull();
    expect(within(table).getByText("50 / 99 (50.5%)").closest("[data-slot=badge]")).toBeNull();
  });

  it("judges the hook column by the hook rule and the tool column by the tool rule", async () => {
    vi.mocked(overviewApi.get).mockResolvedValue({
      ...overview(),
      harnessVersions: [
        {
          ...overview().harnessVersions[0]!,
          toolCalls: 400,
          toolFailures: 16, // 4%: below the tool threshold, above the hook threshold
          hooks: 400,
          hookFailures: 12, // 3%: above the hook threshold, below the tool threshold
        },
      ],
    });
    renderApp("/harness");
    const table = await screen.findByRole("table");
    expect(within(table).getByText("16 / 400 (4%)").closest("[data-slot=badge]")).toBeNull();
    expect(within(table).getByText("12 / 400 (3%)").closest("[data-slot=badge]")).toHaveAttribute(
      "data-variant",
      "warning",
    );
  });

  it("shows the same text and decision at a midpoint on Home and on Harness: 4.95% is 5% and warns", async () => {
    vi.mocked(overviewApi.get).mockResolvedValue({
      ...overview(),
      toolCalls: 2000,
      toolFailures: 99,
      hooks: 2000,
      hookFailures: 39,
      harnessVersions: [
        { ...overview().harnessVersions[0]!, toolCalls: 2000, toolFailures: 99, hooks: 2000, hookFailures: 39 },
      ],
    });
    const home = renderApp("/");
    const tile = (await screen.findByText("Tool failures")).parentElement!;
    expect(within(tile).getByText(/^5% of 2,000 tool calls/)).toBeInTheDocument();
    expect(within(tile).getByText("Warning: 5% or more")).toBeInTheDocument();
    home.unmount();
    renderApp("/harness");
    const table = await screen.findByRole("table");
    expect(within(table).getByText("99 / 2,000 (5%)").closest("[data-slot=badge]")).not.toBeNull();
    expect(within(table).getByText("39 / 2,000 (2%)").closest("[data-slot=badge]")).not.toBeNull();
    expect(screen.getByText(/39 hook failures of 2,000 hook runs \(2%\)/)).toBeInTheDocument();
  });

  it("reads the hook total correctly for one failure, one run and for no runs", async () => {
    vi.mocked(overviewApi.get).mockResolvedValue({ ...overview(), hooks: 1, hookFailures: 1 });
    const first = renderApp("/harness");
    expect(await screen.findByText(/1 hook failure of 1 hook run\b/)).toBeInTheDocument();
    first.unmount();
    vi.mocked(overviewApi.get).mockResolvedValue({ ...overview(), hooks: 0, hookFailures: 0 });
    renderApp("/harness");
    expect(await screen.findByText(/No hook runs recorded/)).toBeInTheDocument();
  });

  it("does not show the hook total on Home", async () => {
    renderApp("/");
    await screen.findByRole("link", { name: "Fix the scheduler" });
    expect(screen.queryByText(/hook failures/)).not.toBeInTheDocument();
  });

  it("shows inventory errors next to the version evidence on the Harness page", async () => {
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
    expect(await screen.findByText(/Session evidence: 2 \/ 110/)).toBeInTheDocument();
    expect(screen.getByRole("table")).toBeInTheDocument();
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

const PAUSED_TITLE = "A made-up paused title";
const PAUSED_CONTEXT = "A made-up context sentence.";

const pausedView = (confirmable: boolean) => {
  const view = makeConsentView();
  view.usageHistory.state = "given";
  view.ownSessions = {
    flagRaised: true,
    confirmable,
    paused: true,
    raised: [{ source: "claude", kind: confirmable ? "other-owner" : "not-local", reason: "A made-up reason." }],
    block: confirmable
      ? {
          heading: "A made-up question?",
          warning: "A made-up warning.",
          confirmation: "A made-up confirmation.",
          consequence: "A made-up consequence.",
          record: "A made-up record.",
        }
      : null,
    banner: { title: PAUSED_TITLE, context: PAUSED_CONTEXT },
    notices: [
      { id: "paused", text: "A made-up paused notice." },
      ...(confirmable ? [{ id: "resume", text: "A made-up resume notice." }] : []),
    ],
  };
  return view;
};

const clearedView = (state: "given" | "withdrawn") => {
  const view = makeConsentView();
  view.usageHistory.state = state;
  return view;
};

describe("Home, paused storing of usage history", () => {
  const spies: { mockRestore: () => void }[] = [];

  /** The consent view is what `answer.current` holds at the moment it is read. */
  const serve = (initial: ReturnType<typeof makeConsentView>) => {
    const answer = { current: initial };
    const consent = vi.spyOn(usageHistoryApi, "consent").mockImplementation(() => Promise.resolve(answer.current));
    spies.push(consent);
    return { answer, consent };
  };

  beforeEach(() => {
    vi.mocked(appUpdateApi.get)
      .mockReset()
      .mockResolvedValue(appUpdate({ available: true, latestVersion: "1.2.4", latestTag: "v1.2.4" }));
    vi.mocked(overviewApi.get).mockReset().mockResolvedValue(overview());
    vi.mocked(overviewApi.updates).mockReset().mockResolvedValue([]);
    vi.mocked(overviewApi.claudeStatusLine).mockReset().mockResolvedValue({ status: "ok", message: null });
    vi.mocked(overviewApi.claudeAllowance).mockReset().mockResolvedValue({
      status: "unavailable",
      updatedAt: null,
      fiveHour: null,
      sevenDay: null,
      message: "A made-up allowance message.",
    });
  });

  afterEach(() => spies.splice(0).forEach((spy) => spy.mockRestore()));

  it.each([
    ["CanBeConfirmed", true],
    ["CannotBeConfirmed", false],
  ])("HomeBanner_Paused_%s_ShowsWarningAndLinksToTheCard", async (_name, confirmable) => {
    serve(pausedView(confirmable));
    renderApp("/");

    const banner = await screen.findByRole("status", { name: "Usage history" });

    expect(banner).toHaveAttribute("data-variant", "warning");
    expect(within(banner).getByText(PAUSED_TITLE)).toBeInTheDocument();
    expect(within(banner).getByRole("link", { name: "Open Settings" })).toHaveAttribute(
      "href",
      "/settings#usage-history",
    );
  });

  it("HomeBanner_Paused_StandsAboveTheInfoBanners", async () => {
    serve(pausedView(true));
    renderApp("/");

    const warning = await screen.findByRole("status", { name: "Usage history" });
    const info = await screen.findByRole("status", { name: "Application update" });

    expect(warning.compareDocumentPosition(info)).toBe(Node.DOCUMENT_POSITION_FOLLOWING);
  });

  it("HomeBanner_Paused_SendsOneConsentRequest", async () => {
    const { consent } = serve(pausedView(true));
    renderApp("/");

    await screen.findByRole("status", { name: "Usage history" });
    await screen.findByRole("status", { name: "Application update" });

    expect(consent).toHaveBeenCalledTimes(1);
  });

  it.each([
    ["Confirmation", "given" as const],
    ["Withdrawal", "withdrawn" as const],
  ])("HomeBanner_After%s_IsGone", async (name, state) => {
    const user = userEvent.setup();
    const { answer } = serve(pausedView(true));
    const put = vi.spyOn(usageHistoryApi, "answerConsent").mockImplementation(() => {
      answer.current = clearedView(state);
      return Promise.resolve({ deleted: null });
    });
    spies.push(put);
    renderApp("/");
    const banner = await screen.findByRole("status", { name: "Usage history" });

    await user.click(within(banner).getByRole("link", { name: "Open Settings" }));
    const card = within(await screen.findByRole("region", { name: "Usage history" }));
    if (name === "Confirmation") {
      await user.click(await card.findByRole("button", { name: "Resume" }));
      const dialog = within(await screen.findByRole("dialog"));
      await user.click(dialog.getByRole("checkbox"));
      await user.click(dialog.getByRole("button", { name: "Keep" }));
    } else {
      await user.click(await card.findByRole("switch", { name: "Keep usage history" }));
      await user.click(card.getByRole("button", { name: "Yes, delete" }));
    }
    await waitFor(() => expect(card.queryByRole("note")).not.toBeInTheDocument());
    await user.click(screen.getByRole("link", { name: "Home" }));
    await screen.findByRole("status", { name: "Application update" });

    expect(put).toHaveBeenCalledOnce();
    expect(screen.queryByRole("status", { name: "Usage history" })).not.toBeInTheDocument();
  });
});
