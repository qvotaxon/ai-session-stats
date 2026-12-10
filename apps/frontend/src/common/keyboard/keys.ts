import type { KeyboardEvent as ReactKeyboardEvent } from "react";

/** True when focus is in a control that takes typed text, where a shortcut must never fire. */
export const isTextEntry = (target: EventTarget | null): boolean => {
  if (!(target instanceof HTMLElement)) return false;
  if (target.isContentEditable) return true;
  if (target instanceof HTMLTextAreaElement || target instanceof HTMLSelectElement) return true;
  if (!(target instanceof HTMLInputElement)) return false;
  return !["button", "checkbox", "radio", "range", "submit", "reset", "image", "file", "color"].includes(target.type);
};

/** True for a key press that carries a modifier, which single-key shortcuts ignore. */
export const hasModifier = (event: KeyboardEvent | ReactKeyboardEvent) =>
  event.ctrlKey || event.metaKey || event.altKey;

const ITEM_SELECTOR = "[data-list-item]";

/**
 * Keyboard handling for a list of focusable items marked `data-list-item`: J or ArrowDown moves to the next, K or
 * ArrowUp to the previous. Attach it as `onKeyDown` on the list container, so it acts only while focus is inside
 * the list (WCAG 2.2 SC 2.1.4) and never in a text field.
 */
export const handleListKeys = (event: ReactKeyboardEvent<HTMLElement>) => {
  if (event.defaultPrevented || hasModifier(event) || isTextEntry(event.target)) return;
  const step =
    event.key === "j" || event.key === "ArrowDown" ? 1 : event.key === "k" || event.key === "ArrowUp" ? -1 : 0;
  if (step === 0) return;

  const items = Array.from(event.currentTarget.querySelectorAll<HTMLElement>(ITEM_SELECTOR));
  const current = items.findIndex((item) => item === event.target || item.contains(event.target as Node));
  if (current === -1) return;
  const next = items[current + step];
  event.preventDefault();
  next?.focus();
};

/**
 * Keys 1 to 9 select the matching tab. Attach it as `onKeyDown` on the tabs root, so it acts only while the tab
 * list or its panel has focus, and never in a text field.
 */
export const handleTabNumberKeys = (event: ReactKeyboardEvent<HTMLElement>) => {
  if (event.defaultPrevented || hasModifier(event) || isTextEntry(event.target)) return;
  if (!/^[1-9]$/.test(event.key)) return;
  const triggers = event.currentTarget.querySelectorAll<HTMLElement>('[role="tablist"] [role="tab"]:not([disabled])');
  const trigger = triggers[Number(event.key) - 1];
  if (!trigger) return;
  event.preventDefault();
  trigger.focus();
};
