import { Button } from "@/components/ui/button";
import { showToast } from "@/common/toast";
import { toApiError } from "@/infrastructure/api";
import type { UsageHistory } from "../api";
import { usageHistoryCodeText, usageHistoryErrorText } from "../codeTexts";
import type { ConsentProblem } from "../consentProblem";
import { useStartNewProjectKey } from "../useUsageHistoryActions";
import { ConsentPromptProblem } from "./ConsentPromptProblem";

/** Failures after which the same call can succeed; after any other code the row says what holds now. */
const RETRYABLE = new Set([null, "project-key-failed", "folder-not-restricted"]);

export const PROJECT_KEY_REASON_ID = "usage-history-project-key-reason";

interface ProjectKeyRowProps {
  usage: UsageHistory;
  /** The server's line for a new key while storing is paused. */
  notWhilePaused: string | undefined;
  /** A try has an answer, so the button that had the focus can be gone once the card is read again. */
  onSettled: (button: HTMLElement | null) => void;
}

/**
 * The project key (#555). "Start a new project key" is there only when one can be started; otherwise the reason stands
 * in its place.
 */
export function ProjectKeyRow({ usage, notWhilePaused, onSettled }: ProjectKeyRowProps) {
  const { mutate, isPending, error } = useStartNewProjectKey();
  const { available, reason } = usage.actions.newProjectKey;
  const paused = usage.projectKey === "missing" ? notWhilePaused : undefined;
  const inPlace = paused ?? (available ? undefined : usageHistoryCodeText(reason));

  const start = () => {
    const button = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    mutate(undefined, {
      onSuccess: () => showToast("success", "A new project key is started."),
      onSettled: () => onSettled(button),
    });
  };

  const failure = error ? toApiError(error) : null;
  const problem: ConsentProblem | null = !failure
    ? null
    : RETRYABLE.has(failure.code)
      ? { kind: "failed", action: "withdraw", message: usageHistoryErrorText(failure) }
      : { kind: "ask-again", message: usageHistoryErrorText(failure) };

  return (
    <div role="group" aria-labelledby="usage-history-project-key" className="space-y-2 px-3 py-2.5">
      <div className="flex items-center justify-between gap-4">
        <div className="min-w-0">
          <p id="usage-history-project-key" className="font-medium">
            Project key
          </p>
          <p id="usage-history-project-key-description" className="max-w-xl text-xs text-muted-foreground">
            The stored history keeps the rows of one project together by this key. A new key deletes nothing. Rows
            stored after it are not linked by project to the rows stored before.
          </p>
        </div>
        {inPlace === undefined ? (
          <Button
            variant="outline"
            className="shrink-0"
            aria-describedby="usage-history-project-key-description"
            state={isPending ? "busy" : "idle"}
            onClick={start}
          >
            Start a new project key
          </Button>
        ) : (
          <p id={PROJECT_KEY_REASON_ID} tabIndex={-1} className="max-w-xs text-right text-xs text-muted-foreground">
            {inPlace}
          </p>
        )}
      </div>
      {problem && <ConsentPromptProblem problem={problem} busy={isPending} onTryAgain={start} />}
    </div>
  );
}
