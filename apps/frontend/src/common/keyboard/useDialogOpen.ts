import { useSyncExternalStore } from "react";
import { anyDialogOpen } from "./useGlobalShortcuts";

/** Dialogs are portalled into the body. */
const subscribeToDialogs = (onChange: () => void) => {
  const observer = new MutationObserver(onChange);
  observer.observe(document.body, { childList: true, subtree: true });
  return () => observer.disconnect();
};

/**
 * Whether a dialog is in the document, one that is still closing included. For a dialog that opens by itself, so that it
 * never stacks on another. Its own dialog counts too: ask only before opening.
 */
export const useDialogOpen = () => useSyncExternalStore(subscribeToDialogs, anyDialogOpen, () => false);
