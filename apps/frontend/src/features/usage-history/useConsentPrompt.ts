import { useRef, useState } from "react";
import { useUsageHistoryConsent, type ConsentAnswer } from "./api";
import { useAnswerConsent } from "./useUsageHistoryActions";

export type ConsentQuestion = ConsentAnswer["kind"];

const FIELD = { "usage-history": "usageHistory", "agent-names": "agentNames" } as const;

type Step = "waiting" | ConsentQuestion | "closed";

/**
 * Which consent question is on screen, and sending its answer. It opens on `asks` and then keeps its own step: a new
 * answer of the consent query changes the words of the question, not which question it is. Once closed it stays closed
 * for this load.
 */
export const useConsentPrompt = () => {
  const { data, refetch } = useUsageHistoryConsent();
  const { mutate } = useAnswerConsent();
  const [step, setStep] = useState<Step>("waiting");
  const [sending, setSending] = useState<"give" | "decline" | null>(null);
  // A second click or Esc can arrive before the render that shows the answer as being sent.
  const inFlight = useRef(false);

  if (step === "waiting" && data) {
    if (data.usageHistory.asks) setStep("usage-history");
    else if (data.agentNames.asks) setStep("agent-names");
  }

  const question = step === "waiting" || step === "closed" ? null : step;

  const release = () => {
    inFlight.current = false;
    setSending(null);
  };

  /** After history is kept, the names question follows from a new answer. Without one, nothing more is asked. */
  const stepAfterHistoryKept = async (): Promise<Step> => {
    const read = await refetch();
    const names = read.data?.agentNames;
    return !read.isError && names && (names.state === "not-asked" || names.asks) ? "agent-names" : "closed";
  };

  /** Sends one answer to the question on screen. A failed answer leaves the question open. */
  const answer = (action: "give" | "decline", ownSessions?: { source: string; kind: string }[]) => {
    if (inFlight.current || !question || !data) return;
    inFlight.current = true;
    setSending(action);
    const shown = data[FIELD[question]];
    mutate(
      {
        kind: question,
        action,
        surface: "prompt",
        textVersion: shown.version,
        textRevision: shown.revision,
        textVariant: shown.variant,
        textForm: shown.form,
        ownSessions,
      },
      {
        onSuccess: async () => {
          setStep(question === "usage-history" && action === "give" ? await stepAfterHistoryKept() : "closed");
          release();
        },
        onError: release,
      },
    );
  };

  return {
    question,
    view: question && data ? data[FIELD[question]] : null,
    // The session folders are confirmed with the history, never with the names.
    ownSessions: question === "usage-history" && data?.ownSessions.block ? data.ownSessions : null,
    sending,
    answer,
  };
};
