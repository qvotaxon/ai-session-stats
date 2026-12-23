import { useEffect, useRef, useState } from "react";
import { X } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogTitle } from "@/components/ui/dialog";
import { useConsentPrompt } from "../useConsentPrompt";
import { ConsentTextView } from "./ConsentTextView";
import { StoredHistoryFacts } from "./StoredHistoryFacts";

const MAIN_CONTENT_ID = "main-content";

/**
 * The consent questions of usage history and of names, one dialog that opens by itself (#555). "Keep" and "Do not
 * keep" look the same, and neither is chosen in advance. Closing it declines; a click beside it does nothing.
 */
export function ConsentPrompt() {
  const { question, view, ownSessions, sending, answer } = useConsentPrompt();
  const [confirmed, setConfirmed] = useState(false);
  const [confirmRequired, setConfirmRequired] = useState(false);
  const titleRef = useRef<HTMLHeadingElement>(null);
  const bodyRef = useRef<HTMLDivElement>(null);

  // The names question replaces the history question in the same dialog, so focus goes to its heading.
  useEffect(() => {
    if (question) titleRef.current?.focus();
  }, [question]);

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
    <Dialog open={view !== null} onOpenChange={(open) => !open && answer("decline")}>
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
              <Button
                variant="ghost"
                size="icon-sm"
                aria-label="Close"
                disabled={busy}
                onClick={() => answer("decline")}
              >
                <X aria-hidden="true" />
              </Button>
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
            <div className="flex justify-end gap-2 border-t px-4 py-3">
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
            </div>
          </>
        )}
      </DialogContent>
    </Dialog>
  );
}
