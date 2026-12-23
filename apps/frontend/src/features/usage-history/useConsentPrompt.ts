import { useRef, useState } from "react";
import { toApiError } from "@/infrastructure/api";
import { useUsageHistoryConsent, type ConsentAnswer, type UsageHistoryConsent } from "./api";
import { usageHistoryErrorText } from "./codeTexts";
import { useAnswerConsent } from "./useUsageHistoryActions";

export type ConsentQuestion = ConsentAnswer["kind"];

type Action = "give" | "decline";

/** Why the last answer was not saved, as the dialog has to show it. */
export type ConsentProblem =
  /** A failed save: the same answer can be tried again, and closing leaves without an answer. */
  | { kind: "failed"; action: Action; message: string }
  /** Something changed: the same question is asked again with what is true now. */
  | { kind: "ask-again"; message: string }
  /** The question cannot be answered now: all that is left is to close. */
  | { kind: "stop"; messages: string[] };

const FIELD = { "usage-history": "usageHistory", "agent-names": "agentNames" } as const;

/** The notices that say why a session folder cannot be confirmed. */
const CANNOT_CHECK_NOTICES = new Set(["cannot-switch-on", "cannot-check"]);

type Step = "waiting" | ConsentQuestion | "closed";

/** Whether the question on screen was answered elsewhere, in another tab or in Settings. */
const settledElsewhere = (question: ConsentQuestion, view: UsageHistoryConsent) =>
  question === "usage-history"
    ? !view.usageHistory.asks
    : view.usageHistory.state !== "given" || (view.agentNames.state !== "not-asked" && !view.agentNames.asks);

/**
 * Which consent question is on screen, and sending its answer. It opens on `asks` and then keeps its own step: a new
 * answer of the consent query changes the words of the question, not which question it is. It closes by itself only
 * when the question was settled elsewhere, never while an answer is being sent or while the user has a refusal to read.
 * Once closed it stays closed for this load.
 *
 * While `blocked` it does not open. An open question is not affected.
 */
export const useConsentPrompt = (blocked: boolean) => {
  const { data, isPending, refetch } = useUsageHistoryConsent();
  const { mutate } = useAnswerConsent();
  const [step, setStep] = useState<Step>("waiting");
  const [sending, setSending] = useState<Action | null>(null);
  const [problem, setProblem] = useState<ConsentProblem | null>(null);
  /** Counts the times the question was asked again, so that nothing stays ticked for a text that was not read. */
  const [askedAgain, setAskedAgain] = useState(0);
  // A second click or Esc can arrive before the render that shows the answer as being sent.
  const inFlight = useRef(false);

  const due: ConsentQuestion | null = data?.usageHistory.asks
    ? "usage-history"
    : data?.agentNames.asks
      ? "agent-names"
      : null;
  if (step === "waiting" && due && !blocked) setStep(due);

  const question = step === "waiting" || step === "closed" ? null : step;

  if (question && data && !sending && !problem && settledElsewhere(question, data)) setStep("closed");

  const release = () => {
    inFlight.current = false;
    setSending(null);
  };

  const finish = (next: Step) => {
    setProblem(null);
    setStep(next);
    release();
  };

  /** After history is kept, the names question follows from a new answer. Without one, nothing more is asked. */
  const stepAfterHistoryKept = async (): Promise<Step> => {
    const read = await refetch();
    const names = read.data?.agentNames;
    return !read.isError && names && (names.state === "not-asked" || names.asks) ? "agent-names" : "closed";
  };

  /** What a refused or failed answer leaves on screen. A refusal is shown with a new reading of the view. */
  const handleFailure = async (action: Action, error: unknown) => {
    const failure = toApiError(error);
    const message = usageHistoryErrorText(failure);
    const failed: ConsentProblem = { kind: "failed", action, message };

    switch (failure.code) {
      case "already-given":
        await refetch();
        finish("closed");
        return;
      case "text-outdated":
      case "folder-confirmation-required": {
        const read = await refetch();
        // Without a new reading there is nothing new to ask about.
        setProblem(read.isError ? failed : { kind: "ask-again", message });
        setAskedAgain((count) => count + 1);
        break;
      }
      case "folder-not-confirmable": {
        const read = await refetch();
        const notices = (read.data?.ownSessions.notices ?? [])
          .filter((notice) => CANNOT_CHECK_NOTICES.has(notice.id))
          .map((notice) => notice.text);
        setProblem({ kind: "stop", messages: notices.length > 0 ? notices : [message] });
        break;
      }
      case "consent-required":
        await refetch();
        setProblem({ kind: "stop", messages: [message] });
        break;
      default:
        setProblem(failed);
    }
    release();
  };

  /** Sends one answer to the question on screen. */
  const answer = (action: Action, ownSessions?: { source: string; kind: string }[]) => {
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
          finish(question === "usage-history" && action === "give" ? await stepAfterHistoryKept() : "closed");
        },
        onError: (error) => handleFailure(action, error),
      },
    );
  };

  /**
   * X or Esc. On an open question it declines. After a failed save, or where the question cannot be answered, it closes
   * without sending, so that one question never gets two answers.
   */
  const dismiss = () => {
    if (inFlight.current) return;
    if (problem?.kind === "failed" || problem?.kind === "stop") setStep("closed");
    else answer("decline");
  };

  return {
    /** True while a question is open or due, or the first reading is not in yet: other self-opening dialogs wait. */
    holding: question !== null || (step === "waiting" && (isPending || due !== null)),
    question,
    view: question && data ? data[FIELD[question]] : null,
    // The session folders are confirmed with the history, never with the names.
    ownSessions: question === "usage-history" && data?.ownSessions.block ? data.ownSessions : null,
    sending,
    problem,
    askedAgain,
    answer,
    dismiss,
  };
};
