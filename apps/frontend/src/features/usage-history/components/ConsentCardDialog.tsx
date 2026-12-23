import { useRef, useState } from "react";
import { X } from "lucide-react";
import { showToast } from "@/common/toast";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogTitle } from "@/components/ui/dialog";
import { useUsageHistoryConsent, type ConsentAnswer } from "../api";
import { readRefusal, type ConsentProblem } from "../consentProblem";
import { useAnswerConsent } from "../useUsageHistoryActions";
import { ConsentPromptProblem } from "./ConsentPromptProblem";
import { useOwnSessionsTick } from "../useOwnSessionsTick";
import { ConsentQuestionBody } from "./ConsentQuestionBody";

const KEPT = {
  "usage-history": { field: "usageHistory", toast: "Usage history is on." },
  "agent-names": { field: "agentNames", toast: "Names are kept from now on." },
} as const;

interface ConsentCardDialogProps {
  kind: ConsentAnswer["kind"];
  /** The control that opened the text: the focus returns to it. */
  opener: HTMLElement | null;
  /** Gets the focus after a Keep in place of the opener, which a Keep can remove ("Resume"). */
  afterKeep: HTMLElement | null;
  onClose: () => void;
}

/**
 * A consent text opened from the Settings card (#555). The same view as the prompt, with "Keep" and "Cancel": the user
 * already has an answer, so closing in any way sends nothing. Mount it only while the text is open.
 */
export function ConsentCardDialog({ kind, opener, afterKeep, onClose }: ConsentCardDialogProps) {
  const { data, refetch } = useUsageHistoryConsent();
  const { mutate } = useAnswerConsent();
  const [sending, setSending] = useState(false);
  const [problem, setProblem] = useState<ConsentProblem | null>(null);
  const [askedAgain, setAskedAgain] = useState(0);
  // A second click or Esc can arrive before the render that shows the answer as being sent.
  const inFlight = useRef(false);
  const kept = useRef(false);
  const titleRef = useRef<HTMLHeadingElement>(null);
  const bodyRef = useRef<HTMLDivElement>(null);
  const view = data?.[KEPT[kind].field];
  // The session folders are confirmed with the history, never with the names.
  const ownSessions = kind === "usage-history" && data?.ownSessions.block ? data.ownSessions : null;
  const tick = useOwnSessionsTick(askedAgain, ownSessions);
  const stopped = problem?.kind === "stop";

  const dismiss = () => {
    if (!inFlight.current) onClose();
  };

  const keep = () => {
    if (inFlight.current || !view) return;
    const confirmed = tick.confirm(bodyRef.current);
    if (!confirmed) return;
    inFlight.current = true;
    setSending(true);
    mutate(
      {
        kind,
        action: "give",
        surface: "settings",
        textVersion: view.version,
        textRevision: view.revision,
        textVariant: view.variant,
        textForm: view.form,
        ownSessions: confirmed.ownSessions,
      },
      {
        onSuccess: () => {
          kept.current = true;
          showToast("success", KEPT[kind].toast);
          onClose();
        },
        onError: async (error) => {
          const refusal = await readRefusal("give", error, refetch);
          inFlight.current = false;
          setSending(false);
          if (!refusal.problem) return onClose();
          setProblem(refusal.problem);
          if (refusal.askedAgain) setAskedAgain((count) => count + 1);
        },
      },
    );
  };

  if (!view) return null;

  return (
    <Dialog open onOpenChange={(open) => !open && dismiss()}>
      <DialogContent
        className="flex max-h-[76vh] flex-col"
        aria-describedby={undefined}
        onOpenAutoFocus={(event) => {
          // Neither button gets the focus, so that no answer is one key press away.
          event.preventDefault();
          titleRef.current?.focus();
        }}
        onCloseAutoFocus={(event) => {
          event.preventDefault();
          (kept.current ? afterKeep : opener)?.focus();
        }}
      >
        <div className="flex items-start justify-between gap-2 p-4 pb-3">
          <DialogTitle ref={titleRef} tabIndex={-1} className="leading-snug outline-none">
            {view.text.title}
          </DialogTitle>
          {!stopped && (
            <Button variant="ghost" size="icon-sm" aria-label="Close" disabled={sending} onClick={dismiss}>
              <X aria-hidden="true" />
            </Button>
          )}
        </div>
        <ConsentQuestionBody ref={bodyRef} view={view} ownSessions={ownSessions} tick={tick} />
        <div className="space-y-3 border-t px-4 py-3">
          {problem && <ConsentPromptProblem problem={problem} busy={sending} onTryAgain={keep} />}
          <div className="flex justify-end gap-2">
            <Button variant="outline" disabled={sending} onClick={dismiss}>
              {stopped ? "Close" : "Cancel"}
            </Button>
            {!stopped && (
              <Button variant="outline" state={sending ? "busy" : "idle"} onClick={keep}>
                Keep
              </Button>
            )}
          </div>
        </div>
      </DialogContent>
    </Dialog>
  );
}
