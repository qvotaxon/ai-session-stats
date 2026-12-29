import { useEffect, useRef } from "react";
import { X } from "lucide-react";
import { useDialogOpen } from "@/common/keyboard/useDialogOpen";
import { useUpdateRestartWaiting } from "@/common/updateRestart/updateRestartContext";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogTitle } from "@/components/ui/dialog";
import { useConsentPrompt } from "../useConsentPrompt";
import { ConsentPromptProblem } from "./ConsentPromptProblem";
import { useOwnSessionsTick } from "../useOwnSessionsTick";
import { ConsentQuestionBody } from "./ConsentQuestionBody";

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
  const { holding, question, view, earlierPermission, ownSessions, sending, problem, askedAgain, answer, dismiss } =
    useConsentPrompt(blocked || otherOpen || restarting);
  const titleRef = useRef<HTMLHeadingElement>(null);
  const bodyRef = useRef<HTMLDivElement>(null);
  const closeRef = useRef<HTMLButtonElement>(null);
  const stopped = problem?.kind === "stop";

  const tick = useOwnSessionsTick(JSON.stringify([question, askedAgain]), ownSessions);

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
    const confirmed = tick.confirm(bodyRef.current);
    if (confirmed) answer("give", confirmed.ownSessions);
  };

  const busy = sending !== null;
  // After a failed save, closing sends nothing.
  const closingDeclines = !stopped && problem?.kind !== "failed";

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
            <ConsentQuestionBody ref={bodyRef} view={view} ownSessions={ownSessions} tick={tick} />
            <div className="space-y-3 border-t px-4 py-3">
              {earlierPermission && <p className="text-sm">{earlierPermission}</p>}
              {problem && (
                <ConsentPromptProblem
                  problem={problem}
                  busy={busy}
                  onTryAgain={() =>
                    problem.kind === "failed" && problem.action === "give" ? keep() : answer("decline")
                  }
                />
              )}
              {closingDeclines && (
                <p className="text-xs text-muted-foreground">
                  Closing this counts as Do not keep. You can change it in Settings.
                </p>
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
