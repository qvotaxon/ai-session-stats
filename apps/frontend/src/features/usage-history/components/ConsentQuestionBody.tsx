import type { Ref } from "react";
import type { UsageHistoryConsent } from "../api";
import type { useOwnSessionsTick } from "../useOwnSessionsTick";
import { ConsentTextView } from "./ConsentTextView";
import { StoredHistoryFacts } from "./StoredHistoryFacts";

interface ConsentQuestionBodyProps {
  ref: Ref<HTMLDivElement>;
  view: UsageHistoryConsent["usageHistory"];
  /** Only while a session folder is raised and can be confirmed. */
  ownSessions: UsageHistoryConsent["ownSessions"] | null;
  tick: ReturnType<typeof useOwnSessionsTick>;
}

/** The scrolling middle of a consent dialog: the facts beside a text about stored data, and the text itself. */
export function ConsentQuestionBody({ ref, view, ownSessions, tick }: ConsentQuestionBodyProps) {
  return (
    <div ref={ref} className="min-h-0 space-y-3 overflow-y-auto px-4 pb-3">
      {view.form === "stored-data" && <StoredHistoryFacts />}
      <ConsentTextView
        key={view.text.title}
        text={view.text}
        ownSessions={
          ownSessions?.block
            ? {
                block: ownSessions.block,
                raised: ownSessions.raised,
                confirmed: tick.confirmed,
                onConfirmedChange: tick.onChange,
                confirmRequired: tick.required,
              }
            : undefined
        }
      />
    </div>
  );
}
