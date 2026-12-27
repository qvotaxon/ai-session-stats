import { useEffect, useState } from "react";
import { type ContinueTarget, useContinueSession } from "./useContinueSession";

const DONE_FLASH_MS = 1300;

/** The press states of a button that continues a session, on top of the request itself. */
export const useContinueButton = (sessionId: string, target: ContinueTarget) => {
  const { continueSession, isPending, isSuccess, failure, ...rest } = useContinueSession(sessionId, target);

  // "Done" is a flash of about 1.3 s, then the button returns to rest (components.md, Button states).
  const [flashOver, setFlashOver] = useState(false);
  useEffect(() => {
    if (!isSuccess) return;
    const timer = setTimeout(() => setFlashOver(true), DONE_FLASH_MS);
    return () => clearTimeout(timer);
  }, [isSuccess]);

  const state: "busy" | "failed" | "done" | "idle" = isPending
    ? "busy"
    : failure
      ? "failed"
      : isSuccess && !flashOver
        ? "done"
        : "idle";
  const start = () => {
    setFlashOver(false);
    continueSession();
  };

  return { ...rest, failure, state, start };
};
