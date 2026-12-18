import type { WindowsState } from "./schemas";

export interface NotificationStateMessage {
  /** What Windows says, in one sentence. */
  title: string;
  /** What it means for the user and what they can do. */
  action: string;
  /** Whether the user has something to fix; the card only draws attention to it while the switch is on. */
  needsAction: boolean;
}

/** Shown when the switch is on and Windows blocks the notifications (ADR-0022, "Off and blocked"). */
export const BLOCKED_LEAD = "Notifications are on in Session Insights but Windows blocks them.";

const OPEN_WINDOWS_NOTIFICATIONS = "In Windows Settings, open System, then Notifications";

export const NOTIFICATION_STATE_MESSAGES: Record<WindowsState, NotificationStateMessage> = {
  unknown: {
    title: "Windows status not read yet",
    action:
      "The tray icon reports it to this page. If the tray icon is not there, start Session Insights from the Start menu. This page updates by itself once it is read.",
    needsAction: false,
  },
  enabled: {
    title: "Windows allows notifications from Session Insights",
    action: "Nothing to change in Windows.",
    needsAction: false,
  },
  "disabled-for-application": {
    title: "Windows has notifications turned off for Session Insights",
    action: `${OPEN_WINDOWS_NOTIFICATIONS}, and turn on Session Insights.`,
    needsAction: true,
  },
  "disabled-for-user": {
    title: "Windows has notifications turned off for your account",
    action: `${OPEN_WINDOWS_NOTIFICATIONS}, and turn notifications on.`,
    needsAction: true,
  },
  "disabled-by-group-policy": {
    title: "Your organisation's Windows policy turns notifications off",
    action: "Session Insights cannot change this. Ask your administrator if you want notifications on.",
    needsAction: true,
  },
  "disabled-by-manifest": {
    title: "The app's own registration turns notifications off",
    action: "Run Setup again to repair the registration. If this stays, report it on the project's issue tracker.",
    needsAction: true,
  },
  "not-registered": {
    title: "Session Insights is not registered for notifications on this PC",
    action: "Run Setup again. An update from inside the app does not register it.",
    needsAction: true,
  },
};

/** The states in which Windows itself blocks a notification, as opposed to not knowing or not being registered. */
export const isBlockedByWindows = (state: WindowsState): boolean => state.startsWith("disabled-");
