import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { SINGLE_KEY_SHORTCUTS_KEY } from "@/common/preferences/preferences";
import { renderApp } from "@/common/testSetup/renderHelpers";
import { showToast } from "@/common/toast";
import { appUpdateApi } from "@/features/app-update/api";
import { settingsApi } from "@/features/settings/api/settingsApi";

vi.mock("@/common/toast", () => ({ showToast: vi.fn() }));
vi.spyOn(appUpdateApi, "get");
vi.mock("@/features/settings/api/settingsApi", () => ({ settingsApi: { get: vi.fn(), setTerminal: vi.fn() } }));
vi.mock("@/features/settings/api/protectionApi", () => ({
  protectionApi: {
    get: vi.fn().mockResolvedValue({
      state: "unavailable",
      reason: "This is for installed copies only.",
      rules: [],
      missing: [],
    }),
    enable: vi.fn(),
    disable: vi.fn(),
  },
}));

const SETTINGS = {
  terminal: "cmd",
  terminals: [
    { id: "cmd", label: "Command Prompt", available: true },
    { id: "wt-pwsh", label: "Windows Terminal + PowerShell 7", available: true },
    { id: "gone", label: "Not installed", available: false },
  ],
  notifications: { enabled: false, windowsState: "unknown" as const },
};

describe("Settings", () => {
  beforeEach(() => {
    window.localStorage.clear();
    vi.mocked(showToast).mockReset();
    vi.mocked(appUpdateApi.get).mockReset().mockResolvedValue({
      currentVersion: "1.2.3",
      latestVersion: null,
      latestTag: null,
      available: false,
      error: "none",
      checkedAt: null,
      canUpdate: true,
    });
    vi.mocked(settingsApi.get).mockResolvedValue(SETTINGS);
    vi.mocked(settingsApi.setTerminal).mockResolvedValue({ ...SETTINGS, terminal: "wt-pwsh" });
  });

  it("scrolls to the usage history card for #usage-history once it has loaded", async () => {
    const scroll = vi.spyOn(Element.prototype, "scrollIntoView");
    window.location.hash = "#usage-history";
    renderApp("/settings");

    await screen.findByRole("region", { name: "Usage history" });

    await waitFor(() => expect(scroll.mock.contexts).toContain(document.getElementById("usage-history")));
    window.location.hash = "";
    scroll.mockRestore();
  });

  it("groups the settings in cards of rows, each with a title and a description", async () => {
    renderApp("/settings");

    const terminal = await screen.findByRole("region", { name: "Terminal" });
    expect(
      within(terminal).getByRole("combobox", { name: "Terminal for Continue in CLI" }),
    ).toHaveAccessibleDescription(/Options that are not installed on this machine are disabled/);
    const keyboard = screen.getByRole("region", { name: "Keyboard" });
    expect(within(keyboard).getByRole("switch", { name: "Single-key shortcuts" })).toHaveAccessibleDescription(
      /Ctrl\+K and Esc stay on/,
    );
    const about = screen.getByRole("region", { name: "About and diagnostics" });
    expect(await within(about).findByText("Installed version: 1.2.3")).toBeInTheDocument();
    const notifications = screen.getByRole("region", { name: "Notifications" });
    expect(within(notifications).getByRole("switch", { name: "Windows notifications" })).not.toBeChecked();
  });

  it("saves a terminal choice at once and confirms it with a toast", async () => {
    const user = userEvent.setup();
    renderApp("/settings");

    await user.click(await screen.findByRole("combobox", { name: "Terminal for Continue in CLI" }));
    expect(screen.getByRole("option", { name: "Not installed" })).toHaveAttribute("aria-disabled", "true");
    await user.click(screen.getByRole("option", { name: "Windows Terminal + PowerShell 7" }));

    await waitFor(() => expect(settingsApi.setTerminal).toHaveBeenCalledWith("wt-pwsh"));
    await waitFor(() =>
      expect(showToast).toHaveBeenCalledWith("success", "Terminal set to Windows Terminal + PowerShell 7."),
    );
  });

  it("turns single-key shortcuts off and on at once, with a toast, and stores the choice", async () => {
    const user = userEvent.setup();
    renderApp("/settings");
    const toggle = await screen.findByRole("switch", { name: "Single-key shortcuts" });
    expect(toggle).toBeChecked();

    await user.click(toggle);

    expect(toggle).not.toBeChecked();
    expect(window.localStorage.getItem(SINGLE_KEY_SHORTCUTS_KEY)).toBe("off");
    expect(showToast).toHaveBeenCalledWith("success", "Single-key shortcuts turned off.");

    await user.click(toggle);

    expect(toggle).toBeChecked();
    expect(window.localStorage.getItem(SINGLE_KEY_SHORTCUTS_KEY)).toBe("on");
    expect(showToast).toHaveBeenLastCalledWith("success", "Single-key shortcuts turned on.");
  });

  it("really turns the global single-key shortcuts off", async () => {
    const user = userEvent.setup();
    const { router } = renderApp("/settings");
    await user.click(await screen.findByRole("switch", { name: "Single-key shortcuts" }));

    await user.keyboard("g");
    await user.keyboard("h");

    expect(router.state.location.pathname).toBe("/settings");
  });

  it("keeps both switches named and described while the shortcut help is open on this page", async () => {
    const user = userEvent.setup();
    renderApp("/settings");
    await screen.findByRole("switch", { name: "Single-key shortcuts" });
    await user.click(screen.getByRole("button", { name: "Keyboard shortcuts" }));
    await screen.findByRole("dialog", { name: "Keyboard shortcuts" });

    // The page is hidden from the accessibility tree while the dialog is open.
    const switches = screen.getAllByRole("switch", { hidden: true, name: "Single-key shortcuts" });
    expect(switches).toHaveLength(2);
    expect(new Set(switches.map((toggle) => toggle.id)).size).toBe(2);
    for (const toggle of switches) {
      expect(toggle).toHaveAccessibleName("Single-key shortcuts");
      expect(toggle).toHaveAccessibleDescription(/Ctrl\+K and Esc stay on/);
    }
  });

  it("keeps the Keyboard card when the settings cannot load, and says so in the Terminal and the Notifications place", async () => {
    vi.mocked(settingsApi.get).mockRejectedValue(new Error("Settings unavailable"));
    renderApp("/settings");

    expect(await screen.findByText("Could not load the settings")).toBeInTheDocument();
    expect(await screen.findByText("Could not load the notification settings")).toBeInTheDocument();
    expect(screen.getAllByText("Settings unavailable")).toHaveLength(2);
    expect(screen.getByRole("switch", { name: "Single-key shortcuts" })).toBeInTheDocument();
  });
});
