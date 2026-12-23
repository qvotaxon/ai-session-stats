import { useEffect, useRef, useState } from "react";
import { X } from "lucide-react";
import { useDialogOpen } from "@/common/keyboard/useDialogOpen";
import { useUpdateRestartWaiting } from "@/common/updateRestart/updateRestartContext";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogTitle } from "@/components/ui/dialog";
import { useConsentPrompt } from "../useConsentPrompt";
import { ConsentPromptProblem } from "./ConsentPromptProblem";
import { ConsentTextView } from "./ConsentTextView";
import { StoredHistoryFacts } from "./StoredHistoryFacts";

const MAIN_CONTENT_ID = "main-content";

interface ConsentPromptProps {
  /** True while the command palette or the shortcut help is open, which may not be in the document yet. */
  blocked?: boolean;
  /** Told whether other dialogs that open by themselves have to wait for this one. */
  onHoldingChange?: (holding: boolean) => void;
}

/**
 * The consent questions of usage history and of names, one dialog that opens by itself (#555). "Keep" and "Do not
 * keep" look the same, and neither is chosen in advance. Closing an open question declines; a click beside it does
 * nothing. It waits to open while another dialog is open or an update restart runs, so dialogs never stack.
 */
export function ConsentPrompt({ blocked = false, onHoldingChange }: ConsentPromptProps) {
  const otherOpen = useDialogOpen();
  const restarting = useUpdateRestartWaiting();
  const { holding, question, view, ownSessions, sending, problem, askedAgain, answer, dismiss } = useConsentPrompt(
    blocked || otherOpen || restarting,
  );
  const [confirmed, setConfirmed] = useState(false);
  const [confirmRequired, setConfirmRequired] = useState(false);
  const titleRef = useRef<HTMLHeadingElement>(null);
  const bodyRef = useRef<HTMLDivElement>(null);
  const closeRef = useRef<HTMLButtonElement>(null);
  const stopped = problem?.kind === "stop";

  // A tick holds for the folders and the text it was made under: it goes when either changes.
  const tickedFor = JSON.stringify([question, askedAgain, ownSessions?.raised.map((f) => [f.source, f.kind])]);
  const [seen, setSeen] = useState(tickedFor);
  if (seen !== tickedFor) {
    setSeen(tickedFor);
    setConfirmed(false);
    setConfirmRequired(false);
  }

  useEffect(() => onHoldingChange?.(holding), [holding, onHoldingChange]);

  // The names question replaces the history question in the same dialog, so focus goes to its heading.
  useEffect(() => {
    if (question) titleRef.current?.focus();
  }, [question]);

  // The two answer buttons make way for one that sends nothing, and the focus would be lost with them.
  useEffect(() => {
    if (stopped) closeRef.current?.focus();
  }, [stopped]);

  const keep = () => {
    if (ownSessions && !confirmed) {
      setConfirmRequired(true);
      bodyRef.current?.querySelector<HTMLInputElement>('input[type="checkbox"]')?.focus();
      return;
    }
    answer(
      "give",
      ownSessions?.raised.map(({ source, kind }) => ({ source, kind })),
    );
  };

  const busy = sending !== null;

  return (
    <Dialog open={view !== null} onOpenChange={(open) => !open && dismiss()}>
      <DialogContent
        className="flex max-h-[76vh] flex-col"
        aria-describedby={undefined}
        onInteractOutside={(event) => event.preventDefault()}
        onOpenAutoFocus={(event) => {
          // Neither button gets the focus, so that no answer is one key press away.
          event.preventDefault();
          titleRef.current?.focus();
        }}
        onCloseAutoFocus={(event) => {
          // Nothing opened this dialog, so there is no trigger to return to.
          event.preventDefault();
          document.getElementById(MAIN_CONTENT_ID)?.focus();
        }}
      >
        {question && view && (
          <>
            <div className="flex items-start justify-between gap-2 p-4 pb-3">
              <DialogTitle ref={titleRef} tabIndex={-1} className="leading-snug outline-none">
                {view.text.title}
              </DialogTitle>
              {!stopped && (
                <Button variant="ghost" size="icon-sm" aria-label="Close" disabled={busy} onClick={dismiss}>
                  <X aria-hidden="true" />
                </Button>
              )}
            </div>
            <div ref={bodyRef} className="min-h-0 space-y-3 overflow-y-auto px-4 pb-3">
              {view.form === "stored-data" && <StoredHistoryFacts />}
              <ConsentTextView
                key={question}
                text={view.text}
                ownSessions={
                  ownSessions?.block
                    ? {
                        block: ownSessions.block,
                        raised: ownSessions.raised,
                        confirmed,
                        onConfirmedChange: (next) => {
                          setConfirmed(next);
                          setConfirmRequired(false);
                        },
                        confirmRequired,
                      }
                    : undefined
                }
              />
            </div>
            <div className="space-y-3 border-t px-4 py-3">
              {problem && (
                <ConsentPromptProblem
                  problem={problem}
                  busy={busy}
                  onTryAgain={() =>
                    problem.kind === "failed" && problem.action === "give" ? keep() : answer("decline")
                  }
                />
              )}
              <div className="flex justify-end gap-2">
                {stopped ? (
                  <Button ref={closeRef} variant="outline" onClick={dismiss}>
                    Close
                  </Button>
                ) : (
                  <>
                    <Button
                      variant="outline"
                      state={sending === "decline" ? "busy" : "idle"}
                      disabled={sending === "give"}
                      onClick={() => answer("decline")}
                    >
                      Do not keep
                    </Button>
                    <Button
                      variant="outline"
                      state={sending === "give" ? "busy" : "idle"}
                      disabled={sending === "decline"}
                      onClick={keep}
                    >
                      Keep
                    </Button>
                  </>
                )}
              </div>
            </div>
          </>
        )}
      </DialogContent>
    </Dialog>
  );
}
