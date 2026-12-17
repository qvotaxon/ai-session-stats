import { Link } from "@tanstack/react-router";
import { Info } from "lucide-react";
import { useEffect, useState, useSyncExternalStore } from "react";
import { otherDialogOpen } from "@/common/keyboard/useGlobalShortcuts";
import { Button } from "@/components/ui/button";
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogTitle } from "@/components/ui/dialog";
import { LAST_SEEN_KEY, isPlainVersion, readLastSeen } from "./lastSeen";
import { countsLine } from "./countsLine";
import type { Summary } from "./parseChangelog";
import { useWhatsNew } from "./useWhatsNew";

type Phase = { kind: "waiting" } | { kind: "open"; summary: Summary; version: string } | { kind: "closed" };

/** Whether some other dialog is in the document. Dialogs are portalled into the body, so its children are watched. */
const subscribeToDialogs = (onChange: () => void) => {
  const observer = new MutationObserver(onChange);
  observer.observe(document.body, { childList: true, subtree: true });
  return () => observer.disconnect();
};
const useOtherDialogOpen = () => useSyncExternalStore(subscribeToDialogs, otherDialogOpen, () => false);

const MAIN_CONTENT_ID = "main-content";

interface WhatsNewDialogProps {
  /** The page in view: the Changelog page already lists everything, so the dialog never opens over it. */
  pathname: string;
  /** True while the command palette or the shortcut help is open: a dialog never stacks on a dialog. */
  blocked: boolean;
}

/**
 * Tells the user once, after an update, what the new version brought. It opens by itself on load, so it waits for any
 * other dialog, records the version as seen as it opens, and does not open when that cannot be recorded.
 */
export const WhatsNewDialog = ({ pathname, blocked }: WhatsNewDialogProps) => {
  const { summary, version, markShown, drop } = useWhatsNew(pathname);
  const otherOpen = useOtherDialogOpen();
  const [phase, setPhase] = useState<Phase>({ kind: "waiting" });

  const ready = summary !== null && version !== null && !blocked && !otherOpen && phase.kind === "waiting";
  useEffect(() => {
    if (!ready) return;
    // Deferred by a tick so it never opens in the same commit as the dialog that just closed.
    const timer = window.setTimeout(() => {
      if (!markShown()) {
        // Nothing could be stored: opening would repeat on every load.
        drop();
        return;
      }
      setPhase({ kind: "open", summary, version });
    }, 0);
    return () => window.clearTimeout(timer);
  }, [ready, summary, version, markShown, drop]);

  // Another tab of this browser profile that shows or has shown it makes this one unnecessary. This only listens.
  const pending = summary !== null;
  useEffect(() => {
    if (!pending || readLastSeen() === "unavailable") return;
    const onStorage = (event: StorageEvent) => {
      if (event.key === LAST_SEEN_KEY && event.newValue !== null && isPlainVersion(event.newValue)) drop();
    };
    window.addEventListener("storage", onStorage);
    return () => window.removeEventListener("storage", onStorage);
  }, [pending, drop]);

  const shown = phase.kind === "open" ? phase : null;
  const open = shown !== null && summary !== null;
  const close = () => setPhase({ kind: "closed" });

  return (
    <Dialog open={open} onOpenChange={(next) => !next && close()}>
      <DialogContent
        onCloseAutoFocus={(event) => {
          // Nothing opened this dialog, so there is no trigger to return to.
          event.preventDefault();
          document.getElementById(MAIN_CONTENT_ID)?.focus();
        }}
      >
        {shown && (
          <>
            <div className="space-y-1 p-4 pb-3">
              <DialogTitle className="flex items-center gap-2">
                <Info aria-hidden className="size-4 text-brand" />
                {shown.summary.heading}
              </DialogTitle>
              <DialogDescription>
                Session Insights was updated to v{shown.version}. Here is what changed.
              </DialogDescription>
            </div>
            <div className="space-y-3 px-4 pb-3 text-sm">
              {shown.summary.kind === "deps-only" ? (
                <p>This version updates dependencies only.</p>
              ) : (
                <>
                  {shown.summary.listed.features.length > 0 && (
                    <ItemList label="Features" items={shown.summary.listed.features} />
                  )}
                  {shown.summary.listed.fixes.length > 0 && (
                    <ItemList label="Bug fixes" items={shown.summary.listed.fixes} />
                  )}
                  {countsLine(shown.summary.counts) && (
                    <p className="text-muted-foreground">{countsLine(shown.summary.counts)}</p>
                  )}
                </>
              )}
            </div>
            <div className="flex justify-end gap-2 border-t px-4 py-3">
              <DialogClose asChild>
                <Button variant="outline">Close</Button>
              </DialogClose>
              <Button asChild>
                <Link to="/changelog" onClick={close}>
                  Open the changelog
                </Link>
              </Button>
            </div>
          </>
        )}
      </DialogContent>
    </Dialog>
  );
};

const ItemList = ({ label, items }: { label: string; items: string[] }) => (
  <ul aria-label={label} className="list-disc space-y-1 pl-5">
    {items.map((item) => (
      <li key={item}>{item}</li>
    ))}
  </ul>
);
