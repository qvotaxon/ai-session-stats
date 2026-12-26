import { useState } from "react";
import type { UsageHistoryConsent } from "./api";

/**
 * The tick of the own-sessions box. It holds for the folders and the text it was made under: it goes when `question` or
 * the raised folders change.
 */
export const useOwnSessionsTick = (question: unknown, ownSessions: UsageHistoryConsent["ownSessions"] | null) => {
  const [confirmed, setConfirmed] = useState(false);
  const [required, setRequired] = useState(false);
  const tickedFor = JSON.stringify([question, ownSessions?.raised.map((folder) => [folder.source, folder.kind])]);
  const [seen, setSeen] = useState(tickedFor);
  if (seen !== tickedFor) {
    setSeen(tickedFor);
    setConfirmed(false);
    setRequired(false);
  }

  return {
    confirmed,
    required,
    onChange: (next: boolean) => {
      setConfirmed(next);
      setRequired(false);
    },
    /**
     * Call on Keep. Answers the folders to send with it, or `false` when the box still has to be ticked, which then gets
     * the focus and says so.
     */
    confirm: (body: HTMLElement | null) => {
      if (ownSessions && !confirmed) {
        setRequired(true);
        body?.querySelector<HTMLInputElement>('input[type="checkbox"]')?.focus();
        return false as const;
      }
      return { ownSessions: ownSessions?.raised.map(({ source, kind }) => ({ source, kind })) };
    },
  };
};
