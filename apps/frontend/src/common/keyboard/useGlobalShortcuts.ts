import { useEffect, useEffectEvent, useRef } from "react";
import { hasModifier, isTextEntry } from "./keys";

const GO_WINDOW_MS = 1500;

export interface GlobalShortcutHandlers {
  /** The "Single-key shortcuts" preference. When false only the modifier shortcut stays on. */
  singleKeyEnabled: boolean;
  onTogglePalette: () => void;
  onHelp: () => void;
  onToggleTheme: () => void;
  onToggleSidebar: () => void;
  onFocusSearch: () => void;
  /** Called with the key that followed `G`. */
  onGo: (key: string) => void;
}

/** True when focus sits inside an open dialog, menu or list popup, which own their keys. */
const inOverlay = (target: EventTarget | null) =>
  target instanceof Element && target.closest('[role="dialog"], [role="alertdialog"], [role="menu"], [role="listbox"]');

/** True while a dialog other than the palette is open: the palette dialog is marked, so it may close itself. */
export const otherDialogOpen = () =>
  document.querySelector('[role="dialog"]:not([data-command-palette]), [role="alertdialog"]') !== null;

/**
 * True while any dialog is in the document, the palette included: Radix keeps a closing dialog in the document until
 * its exit animation ends, so a dialog that opens by itself waits for that too. Ctrl+K uses `otherDialogOpen` instead.
 */
export const anyDialogOpen = () => document.querySelector('[role="dialog"], [role="alertdialog"]') !== null;

/** A Radix Select trigger keeps its typeahead keys. */
const onSelectTrigger = (target: EventTarget | null) =>
  target instanceof Element && target.closest('[role="combobox"]') !== null;

/**
 * Global keyboard shortcuts of docs/design-system/patterns.md. Ctrl+K always works. Every single-key shortcut obeys
 * the preference, never fires in a text field and does not fire while an overlay has focus.
 */
export const useGlobalShortcuts = (handlers: GlobalShortcutHandlers) => {
  const goPending = useRef<number | undefined>(undefined);

  const handle = useEffectEvent((event: KeyboardEvent) => {
    if ((event.ctrlKey || event.metaKey) && !event.altKey && event.key.toLowerCase() === "k") {
      // A dialog never stacks on another dialog (docs/design-system/components.md).
      if (otherDialogOpen()) {
        // Keep the browser's own Ctrl+K from taking over either.
        event.preventDefault();
        return;
      }
      event.preventDefault();
      handlers.onTogglePalette();
      return;
    }
    if (!handlers.singleKeyEnabled || event.defaultPrevented || event.repeat || hasModifier(event)) return;
    if (isTextEntry(event.target) || onSelectTrigger(event.target) || inOverlay(event.target)) return;

    if (goPending.current !== undefined) {
      window.clearTimeout(goPending.current);
      goPending.current = undefined;
      handlers.onGo(event.key.toLowerCase());
      event.preventDefault();
      return;
    }

    switch (event.key) {
      case "g":
        goPending.current = window.setTimeout(() => (goPending.current = undefined), GO_WINDOW_MS);
        break;
      case "?":
        event.preventDefault();
        handlers.onHelp();
        break;
      case "t":
        handlers.onToggleTheme();
        break;
      case "[":
        handlers.onToggleSidebar();
        break;
      case "/":
        event.preventDefault();
        handlers.onFocusSearch();
        break;
    }
  });

  useEffect(() => {
    const listener = (event: KeyboardEvent) => handle(event);
    document.addEventListener("keydown", listener);
    return () => {
      document.removeEventListener("keydown", listener);
      window.clearTimeout(goPending.current);
      goPending.current = undefined;
    };
  }, []);
};
