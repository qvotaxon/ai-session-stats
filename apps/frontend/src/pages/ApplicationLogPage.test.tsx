import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { renderApp } from "@/common/testSetup/renderHelpers";
import { logsApi } from "@/features/application-log/api/logsApi";
import { settingsApi } from "@/features/settings/api/settingsApi";

vi.mock("@/features/application-log/api/logsApi", () => ({ logsApi: { get: vi.fn() } }));
vi.mock("@/features/settings/api/settingsApi", () => ({ settingsApi: { get: vi.fn() } }));

const getLog = vi.mocked(logsApi.get);

describe("Application Log", () => {
  beforeEach(() => {
    getLog.mockReset();
    getLog.mockResolvedValue({
      fileName: "session-insights-20261112.log",
      content: "[ERR] Session indexing failed\n   at Example()",
      truncated: false,
    });
    vi.mocked(settingsApi.get).mockResolvedValue({
      terminal: "cmd",
      terminals: [],
      notifications: { enabled: false, windowsState: "unknown" },
    });
  });

  it("is reachable from Settings only, as a child page, and navigates to the log page", async () => {
    const user = userEvent.setup();
    const { router } = renderApp("/settings");
    await screen.findByRole("heading", { name: "Settings", level: 1 });
    // Neither the main nor the system navigation (the whole sidebar) links the log.
    expect(within(screen.getByRole("complementary")).queryByRole("link", { name: /log/i })).toBeNull();

    await user.click(screen.getByRole("link", { name: "Application log" }));

    expect(await screen.findByRole("heading", { name: "Application log", level: 1 })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe("/application-log");
    expect(await screen.findByLabelText("Application log contents")).toHaveTextContent("Session indexing failed");
  });

  it("refreshes the log and copies the displayed diagnostics", async () => {
    const user = userEvent.setup();
    renderApp("/application-log");
    await screen.findByLabelText("Application log contents");
    await user.click(screen.getByRole("button", { name: "Copy log" }));
    expect(await navigator.clipboard.readText()).toBe("[ERR] Session indexing failed\n   at Example()");
    expect(await screen.findByRole("status")).toHaveTextContent("Log copied.");

    getLog.mockResolvedValue({
      fileName: "session-insights-20261112.log",
      content: "[WRN] Could not load the settings file",
      truncated: true,
    });
    await user.click(screen.getByRole("button", { name: "Refresh" }));

    await waitFor(() => expect(screen.getByLabelText("Application log contents")).toHaveTextContent("settings file"));
    expect(screen.getByText(/Showing only the last 256 KiB/)).toBeInTheDocument();
  });

  it("lists entries on one line each and shows the whole entry, wrapped, in a detail view", async () => {
    const user = userEvent.setup();
    const longMessage = "Could not read the transcript ".repeat(12).trim();
    getLog.mockResolvedValue({
      fileName: "session-insights-20261112.log",
      content: [
        `2026-11-12 09:14:03.412 +01:00 [ERR] ${longMessage}`,
        "System.IO.IOException: The file is in use.",
        "   at Example.Read()",
        "2026-11-12 09:14:04.001 +01:00 [INF] Indexing finished",
      ].join("\n"),
      truncated: false,
    });
    renderApp("/application-log");

    const table = await screen.findByRole("table", { name: "Application log contents" });
    const rows = within(table).getAllByRole("row");
    expect(rows).toHaveLength(3);
    expect(within(rows[1]).getByText("Error")).toBeInTheDocument();
    expect(within(rows[1]).getByText("2026-11-12 09:14:03")).toBeInTheDocument();
    expect(within(rows[1]).getByText(longMessage)).toHaveClass("truncate");
    expect(within(rows[1]).queryByText(/IOException/)).not.toBeInTheDocument();
    expect(within(rows[2]).getByText("Info")).toBeInTheDocument();

    await user.click(rows[1]);

    const dialog = await screen.findByRole("dialog", { name: "Log entry" });
    expect(within(dialog).getByLabelText("Log entry text")).toHaveTextContent(/IOException: The file is in use\./);
    expect(within(dialog).getByText("2026-11-12 09:14:03.412 +01:00")).toBeInTheDocument();
  });

  it("opens an entry from the keyboard and moves between rows with the arrow keys", async () => {
    const user = userEvent.setup();
    getLog.mockResolvedValue({ fileName: null, content: "[INF] First entry\n[WRN] Second entry", truncated: false });
    renderApp("/application-log");
    const table = await screen.findByRole("table", { name: "Application log contents" });

    // Each row's message is a button; only one is in the tab order, and the arrow keys move between rows.
    const [first, second] = within(table).getAllByRole("button");
    expect(first).toHaveAttribute("tabindex", "0");
    expect(second).toHaveAttribute("tabindex", "-1");
    first.focus();
    await user.keyboard("{ArrowDown}");
    expect(second).toHaveFocus();
    expect(second).toHaveAttribute("tabindex", "0");
    await user.keyboard("{Enter}");

    expect(await screen.findByRole("dialog", { name: "Log entry" })).toHaveTextContent("[WRN] Second entry");
    await user.keyboard("{Escape}");
    await waitFor(() => expect(screen.queryByRole("dialog", { name: "Log entry" })).not.toBeInTheDocument());
  });

  it("returns focus to the entry's button after Esc and after the Close button", async () => {
    const user = userEvent.setup();
    getLog.mockResolvedValue({ fileName: null, content: "[INF] First entry\n[WRN] Second entry", truncated: false });
    renderApp("/application-log");
    const table = await screen.findByRole("table", { name: "Application log contents" });
    const second = within(table).getByRole("button", { name: "Second entry" });
    expect(second).toHaveAttribute("aria-haspopup", "dialog");

    await user.click(second);
    await screen.findByRole("dialog", { name: "Log entry" });
    await user.keyboard("{Escape}");
    await waitFor(() => expect(second).toHaveFocus());

    await user.click(within(table).getByRole("button", { name: "First entry" }));
    await user.click(
      within(await screen.findByRole("dialog", { name: "Log entry" })).getByRole("button", { name: "Close" }),
    );
    await waitFor(() => expect(within(table).getByRole("button", { name: "First entry" })).toHaveFocus());
  });

  it("keeps one entry in the tab order when a refresh returns fewer entries", async () => {
    const user = userEvent.setup();
    getLog.mockResolvedValue({
      fileName: null,
      content: "[INF] First entry\n[INF] Second entry\n[INF] Third entry",
      truncated: false,
    });
    renderApp("/application-log");
    const table = await screen.findByRole("table", { name: "Application log contents" });
    within(table).getByRole("button", { name: "Third entry" }).focus();

    getLog.mockResolvedValue({ fileName: null, content: "[INF] Only entry", truncated: false });
    await user.click(screen.getByRole("button", { name: "Refresh" }));

    const only = await within(table).findByRole("button", { name: "Only entry" });
    expect(only).toHaveAttribute("tabindex", "0");
  });

  it("shows an empty state when no logs exist", async () => {
    getLog.mockResolvedValue({ fileName: null, content: "", truncated: false });
    renderApp("/application-log");

    expect(await screen.findByText("No application log entries available.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Copy log" })).toBeDisabled();
  });

  it("shows read failures and retries instead of showing an empty log", async () => {
    const user = userEvent.setup();
    getLog.mockRejectedValueOnce(new Error("Cannot read log file"));
    renderApp("/application-log");
    expect(await screen.findByText("Cannot read log file")).toBeInTheDocument();
    expect(screen.queryByText("No application log entries available.")).not.toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Try again" }));
    expect(await screen.findByLabelText("Application log contents")).toHaveTextContent("Session indexing failed");
  });

  it("reports clipboard failures without hiding the log", async () => {
    const user = userEvent.setup();
    vi.spyOn(navigator.clipboard, "writeText").mockRejectedValueOnce(new Error("Clipboard denied"));
    renderApp("/application-log");
    await screen.findByLabelText("Application log contents");

    await user.click(screen.getByRole("button", { name: "Copy log" }));

    expect(await screen.findByRole("status")).toHaveTextContent("Could not copy the log");
    expect(screen.getByLabelText("Application log contents")).toBeInTheDocument();
  });
});
