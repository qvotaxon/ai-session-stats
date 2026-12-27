import { useState } from "react";
import { useMutation } from "@tanstack/react-query";
import { showToast } from "@/common/toast";
import { toastApiError } from "@/common/toastApiError";
import { isApiError } from "@/infrastructure/api";
import { continueApi } from "../api/continueApi";

const SESSION_ACTIVE = "session_active";

export type ContinueTarget = "cli" | "desktop";

const targets = {
  cli: {
    start: continueApi.start,
    done: { title: "Terminal opened", message: "The session is resuming in a new window." },
    failed: "Could not open the terminal",
  },
  desktop: {
    start: continueApi.openInDesktop,
    done: { title: "Session opened in Claude Desktop", message: "Continue it in the desktop app." },
    failed: "Could not open the session in Claude Desktop",
  },
} as const;

/** Continues the session in a terminal or the Claude desktop app. A recently active session asks for confirmation before it is forced. */
export const useContinueSession = (sessionId: string, target: ContinueTarget = "cli") => {
  const { start, done, failed } = targets[target];
  const [confirmOpen, setConfirmOpen] = useState(false);

  const mutation = useMutation({
    mutationFn: (force: boolean) => start(sessionId, force),
    // The server runs on this machine: run or fail now. The default would pause while offline and open it later.
    networkMode: "always",
    onSuccess: () => {
      setConfirmOpen(false);
      showToast("success", done.title, done.message);
    },
    onError: (error) => {
      if (isApiError(error, 409) && error.code === SESSION_ACTIVE) {
        setConfirmOpen(true);
      } else if (isApiError(error, 409)) {
        showToast("warn", "Cannot continue yet", error.detail ?? undefined);
      } else {
        toastApiError(error, failed);
      }
    },
  });

  return {
    continueSession: () => mutation.mutate(false),
    forceContinue: () => mutation.mutate(true),
    isPending: mutation.isPending,
    isSuccess: mutation.isSuccess,
    failureTitle: failed,
    /** The last attempt failed and is not waiting on the "looks active" confirmation. */
    failure: mutation.isError && !confirmOpen ? mutation.error : null,
    confirmOpen,
    setConfirmOpen,
  };
};
