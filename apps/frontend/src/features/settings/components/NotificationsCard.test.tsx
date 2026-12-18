import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { renderWithQuery } from "@/common/testSetup/renderHelpers";
import { showToast } from "@/common/toast";
import { ApiError } from "@/infrastructure/api";
import { settingsApi } from "../api/settingsApi";
import { NOTIFICATION_STATE_MESSAGES } from "../notificationState";
import type { Settings, WindowsState } from "../schemas";
import { NotificationsCard } from "./NotificationsCard";

vi.mock("@/common/toast", () => ({ showToast: vi.fn() }));
vi.mock("../api/settingsApi", () => ({
  settingsApi: { get: vi.fn(), setTerminal: vi.fn(), setNotificationsEnabled: vi.fn() },
}));

const api = vi.mocked(settingsApi);

const settings = (enabled: boolean, windowsState: WindowsState): Settings => ({
  terminal: "cmd",
  terminals: [],
  notifications: { enabled, windowsState },
});

const STATES: WindowsState[] = [
  "unknown",
  "enabled",
  "disabled-for-application",
  "disabled-for-user",
  "disabled-by-group-policy",
  "disabled-by-manifest",
  "not-registered",
];

const renderCard = () => renderWithQuery(<NotificationsCard />);

describe("NotificationsCard", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    api.get.mockResolvedValue(settings(false, "unknown"));
  });

  it("shows the switch off by default, named and described, and nothing about a title or transcript being shown", async () => {
    renderCard();

    const card = await screen.findByRole("region", { name: "Notifications" });
    const toggle = within(card).getByRole("switch", { name: "Windows notifications" });
    expect(toggle).not.toBeChecked();
    expect(toggle).toHaveAccessibleDescription(/Off until you turn it on/);
    expect(toggle).toHaveAccessibleDescription(/only a project label and the session source/);
    expect(toggle).toHaveAccessibleDescription(/never a session title, a prompt or a transcript/);
  });

  it("points to the tray's test item and says what the lock screen and a browser prompt do", async () => {
    api.get.mockResolvedValue(settings(true, "enabled"));
    renderCard();

    const card = await screen.findByRole("region", { name: "Notifications" });
    const test = within(card).getByText(/Show a test notification/);
    expect(test).toHaveTextContent(/tray icon/);
    expect(test).toHaveTextContent(/works with the switch off too/);
    expect(within(card).queryByRole("button", { name: /test notification/i })).not.toBeInTheDocument();
    expect(within(card).getByText(/Action Center, on a shared screen/)).toHaveTextContent(
      /on some Windows builds also on the lock screen\. Windows, not Session Insights, controls this/,
    );
    expect(within(card).getByText(/never asks your browser to open an app/)).toHaveTextContent(
      /cancel it and never tick "Always allow"/,
    );
  });

  it("never links to a session-insights: address", async () => {
    renderCard();

    const card = await screen.findByRole("region", { name: "Notifications" });
    expect(card.innerHTML).not.toContain("session-insights:");
    expect(card.querySelectorAll("a")).toHaveLength(0);
  });

  it.each([
    ["unknown", "Windows status not read yet"],
    ["enabled", "Windows allows notifications from Session Insights"],
    ["disabled-for-application", "Windows has notifications turned off for Session Insights"],
    ["disabled-for-user", "Windows has notifications turned off for your account"],
    ["disabled-by-group-policy", "Your organisation's Windows policy turns notifications off"],
    ["disabled-by-manifest", "The app's own registration turns notifications off"],
    ["not-registered", "Session Insights is not registered for notifications on this PC"],
  ] as const)("keeps the agreed wording of %s", (state, title) => {
    expect(NOTIFICATION_STATE_MESSAGES[state].title).toBe(title);
  });

  it("reflects the stored switch", async () => {
    api.get.mockResolvedValue(settings(true, "enabled"));
    renderCard();

    expect(await screen.findByRole("switch", { name: "Windows notifications" })).toBeChecked();
  });

  it("saves the switch at once, sends only that field, and confirms with a toast", async () => {
    const user = userEvent.setup();
    api.setNotificationsEnabled.mockResolvedValue(settings(true, "enabled"));
    renderCard();

    await user.click(await screen.findByRole("switch", { name: "Windows notifications" }));

    await waitFor(() => expect(api.setNotificationsEnabled).toHaveBeenCalledWith(true));
    await waitFor(() => expect(showToast).toHaveBeenCalledWith("success", "Windows notifications turned on."));
    expect(screen.getByRole("switch", { name: "Windows notifications" })).toBeChecked();
    expect(api.setTerminal).not.toHaveBeenCalled();
  });

  it("turns the switch off again with a toast", async () => {
    const user = userEvent.setup();
    api.get.mockResolvedValue(settings(true, "enabled"));
    api.setNotificationsEnabled.mockResolvedValue(settings(false, "enabled"));
    renderCard();

    await user.click(await screen.findByRole("switch", { name: "Windows notifications" }));

    await waitFor(() => expect(api.setNotificationsEnabled).toHaveBeenCalledWith(false));
    await waitFor(() => expect(showToast).toHaveBeenCalledWith("success", "Windows notifications turned off."));
    expect(screen.getByRole("switch", { name: "Windows notifications" })).not.toBeChecked();
  });

  it("shows a failed save in the card, puts the switch back and does not claim success", async () => {
    const user = userEvent.setup();
    api.setNotificationsEnabled.mockRejectedValue(new ApiError("Could not write", 500, "Server error", null));
    renderCard();

    const toggle = await screen.findByRole("switch", { name: "Windows notifications" });
    await user.click(toggle);

    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent("Could not save the notifications setting");
    expect(alert).toHaveTextContent("Nothing was changed.");
    expect(toggle).not.toBeChecked();
    expect(showToast).not.toHaveBeenCalled();
  });

  it("clears the earlier failure when the next save works", async () => {
    const user = userEvent.setup();
    api.setNotificationsEnabled
      .mockRejectedValueOnce(new Error("offline"))
      .mockResolvedValueOnce(settings(true, "enabled"));
    renderCard();
    const toggle = await screen.findByRole("switch", { name: "Windows notifications" });

    await user.click(toggle);
    await screen.findByRole("alert");
    await user.click(toggle);

    await waitFor(() => expect(screen.queryByRole("alert")).not.toBeInTheDocument());
    expect(toggle).toBeChecked();
  });

  it("shows a skeleton while loading and the load error, with a retry, when it fails", async () => {
    api.get.mockRejectedValueOnce(new Error("Settings unavailable")).mockResolvedValue(settings(false, "unknown"));
    const user = userEvent.setup();
    renderCard();

    expect(screen.getByRole("status", { name: "Loading notification settings" })).toBeInTheDocument();
    expect(await screen.findByText("Settings unavailable")).toBeInTheDocument();
    expect(screen.queryByRole("switch")).not.toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Try again" }));

    expect(await screen.findByRole("switch", { name: "Windows notifications" })).toBeInTheDocument();
  });

  describe("the Windows state", () => {
    it.each(STATES)("shows the message of %s and no other state's message", async (state) => {
      api.get.mockResolvedValue(settings(false, state));
      renderCard();

      const status = await screen.findByRole("status", { name: "Windows status" });
      const expected = NOTIFICATION_STATE_MESSAGES[state];
      expect(status).toHaveTextContent(expected.title);
      expect(status).toHaveTextContent(expected.action);
      for (const other of STATES.filter((s) => s !== state)) {
        const message = NOTIFICATION_STATE_MESSAGES[other];
        expect(status).not.toHaveTextContent(message.title);
      }
    });

    it("has a message for every state the server can send, with a title and something the user can do or know", () => {
      expect(Object.keys(NOTIFICATION_STATE_MESSAGES).sort()).toEqual([...STATES].sort());
      for (const message of Object.values(NOTIFICATION_STATE_MESSAGES)) {
        expect(message.title.length).toBeGreaterThan(10);
        expect(message.action.length).toBeGreaterThan(20);
      }
    });

    it.each([
      "disabled-for-application",
      "disabled-for-user",
      "disabled-by-group-policy",
      "disabled-by-manifest",
    ] as const)("says Windows blocks the notifications when the switch is on and the state is %s", async (state) => {
      api.get.mockResolvedValue(settings(true, state));
      renderCard();

      const status = await screen.findByRole("status", { name: "Windows status" });
      expect(status).toHaveTextContent("Notifications are on in Session Insights but Windows blocks them.");
    });

    it("does not say Windows blocks them when the switch is off", async () => {
      api.get.mockResolvedValue(settings(false, "disabled-for-user"));
      renderCard();

      const status = await screen.findByRole("status", { name: "Windows status" });
      expect(status).not.toHaveTextContent("Notifications are on in Session Insights but Windows blocks them.");
    });

    it("tells the user to run Setup again when the app is not registered, with the switch on or off", async () => {
      for (const enabled of [true, false]) {
        api.get.mockResolvedValue(settings(enabled, "not-registered"));
        const { unmount } = renderCard();
        const status = await screen.findByRole("status", { name: "Windows status" });
        expect(status).toHaveTextContent(/Run Setup again/);
        unmount();
      }
    });

    it("keeps a status icon hidden from assistive technology, so the text carries the meaning", async () => {
      api.get.mockResolvedValue(settings(true, "disabled-by-group-policy"));
      renderCard();

      const status = await screen.findByRole("status", { name: "Windows status" });
      expect(status.querySelector("svg")).toHaveAttribute("aria-hidden", "true");
    });
  });
});
