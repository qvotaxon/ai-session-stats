import type { SessionSource } from "@/features/sessions/schemas";
import { useUsageHistoryConsent } from "./api";

/**
 * Of the CLIs whose sessions a run uses, those whose session folder may not be the user's own (#958). None while usage
 * history is on and not paused, because the user has then confirmed the folders. A raised flag without a folder (they
 * could not be read at all) counts for every CLI used. This only informs: nothing is refused or stored.
 */
export const useFlaggedFolders = (used: readonly SessionSource[]): SessionSource[] => {
  const { data } = useUsageHistoryConsent();
  if (!data) return [];
  const { ownSessions, usageHistory } = data;
  if (!ownSessions.flagRaised || (usageHistory.state === "given" && !ownSessions.paused)) return [];
  return used.filter(
    (source) => ownSessions.raised.length === 0 || ownSessions.raised.some((folder) => folder.source === source),
  );
};
