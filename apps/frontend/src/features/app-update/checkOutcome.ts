import { formatTime } from "@/lib/format";
import { appUpdateErrorText, type AppUpdateCheck } from "./api";

export interface CheckOutcome {
  /** `error` gets the failure icon and colour, the others the plain text colour. */
  tone: "error" | "info";
  text: string;
}

/** The sentence shown next to "Check for updates" for the result of a live check (criterion 15). */
export const describeCheck = (result: AppUpdateCheck): CheckOutcome => {
  const when = result.checkedAt ? formatTime(result.checkedAt) : null;
  const cached = !result.fresh ? ` Checked less than 15 minutes ago${when ? `, at ${when}` : ""}.` : "";
  const errorText = appUpdateErrorText(result.error);
  if (errorText) return { tone: "error", text: `${errorText}${cached}` };
  if (result.available && result.latestTag) return { tone: "info", text: `${result.latestTag} is available.${cached}` };
  if (!result.fresh) return { tone: "info", text: `You are up to date.${cached}` };
  return { tone: "info", text: `You are up to date${when ? ` (checked ${when})` : ""}.` };
};
