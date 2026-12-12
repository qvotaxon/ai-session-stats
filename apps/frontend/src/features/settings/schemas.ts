import { z } from "zod";

export const terminalOptionSchema = z.object({
  id: z.string(),
  label: z.string(),
  available: z.boolean(),
});

/** What Windows says about notifications from this app, as the tray last reported it (kebab-case on the wire). */
export const windowsStateSchema = z.enum([
  "unknown",
  "enabled",
  "disabled-for-application",
  "disabled-for-user",
  "disabled-by-group-policy",
  "disabled-by-manifest",
  "not-registered",
]);

export const notificationSettingsSchema = z.object({
  enabled: z.boolean(),
  windowsState: windowsStateSchema,
});

export const settingsSchema = z.object({
  terminal: z.string(),
  terminals: z.array(terminalOptionSchema),
  notifications: notificationSettingsSchema,
});

export type TerminalOption = z.infer<typeof terminalOptionSchema>;
export type WindowsState = z.infer<typeof windowsStateSchema>;
export type Settings = z.infer<typeof settingsSchema>;
