let keyboard = false;

if (typeof document !== "undefined") {
  // Capture phase, so the last input is known before any focus handler runs.
  document.addEventListener("keydown", () => (keyboard = true), true);
  document.addEventListener("pointerdown", () => (keyboard = false), true);
}

/** Whether the last input was a key press. Focus after a mouse click (also a scripted one) is not keyboard focus. */
export const lastInputWasKeyboard = () => keyboard;
