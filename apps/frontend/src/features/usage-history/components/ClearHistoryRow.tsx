import { useEffect, useRef, useState } from "react";
import { Button } from "@/components/ui/button";
import { InlineConfirm } from "@/components/ui/inline-confirm";
import type { UsageHistory } from "../api";
import { clearConfirmation } from "../cardRules";
import { usageHistoryCodeText, usageHistoryErrorText } from "../codeTexts";
import type { ConsentProblem } from "../consentProblem";
import type { ClearRetryState } from "../useClearRetry";
import { ClearPendingNotice } from "./ClearPendingNotice";
import { ConsentPromptProblem } from "./ConsentPromptProblem";

/** Codes after which another Clear from here is not the way: the text beside it, or the notice, says what finishes it. */
const NO_RETRY = new Set(["clear-not-finished", "withdrawal-not-finished"]);

/** Why the Clear did not happen. It takes the focus: the Clear button had it, and the card was loaded again. */
const ClearFailure = ({ clear, onTryAgain }: { clear: ClearRetryState; onTryAgain: () => void }) => {
  const box = useRef<HTMLDivElement>(null);
  useEffect(() => box.current?.focus(), []);
  if (!clear.error) return null;

  const message = usageHistoryErrorText(clear.error);
  const problem: ConsentProblem = NO_RETRY.has(clear.error.code ?? "")
    ? { kind: "ask-again", message }
    : { kind: "failed", action: "withdraw", message };

  return (
    <div ref={box} tabIndex={-1}>
      <ConsentPromptProblem problem={problem} busy={clear.busy} onTryAgain={onTryAgain} />
    </div>
  );
};

interface ClearHistoryRowProps {
  usage: UsageHistory | undefined;
  /** The Clear behind the confirmation of this row. */
  clear: ClearRetryState;
  /** "Try again" of a Clear that did not finish, which needs no confirmation. */
  retry: ClearRetryState;
  /** The server's line for history that is stored without a record of the permission. */
  withoutRecord: string | undefined;
}

/** The Clear of the stored history (#555). It is always there, disabled with its reason when there is nothing to do. */
export function ClearHistoryRow({ usage, clear, retry, withoutRecord }: ClearHistoryRowProps) {
  const [confirming, setConfirming] = useState(false);
  const button = useRef<HTMLButtonElement>(null);
  const action = usage?.actions.clear;
  const unavailable = action?.available === false;

  const ask = () => {
    clear.forget();
    setConfirming(true);
  };
  const close = () => {
    setConfirming(false);
    button.current?.focus();
  };

  return (
    <div className="space-y-2 px-3 py-2.5">
      <div className="flex items-center justify-between gap-4">
        <div className="min-w-0">
          <p className="font-medium">Clear usage history</p>
          <p id="usage-history-clear-description" className="max-w-xl text-xs text-muted-foreground">
            Deletes the stored history and names. Your permission stays as it is.
            {unavailable && ` ${usageHistoryCodeText(action.reason)}`}
          </p>
        </div>
        <div className="flex shrink-0 flex-col items-end gap-2">
          <Button
            ref={button}
            variant="outline"
            aria-describedby="usage-history-clear-description"
            disabled={unavailable}
            state={clear.busy ? "busy" : "idle"}
            onClick={ask}
          >
            Clear
          </Button>
          {confirming && (
            <InlineConfirm
              question={clearConfirmation(usage)}
              yes="Yes, clear"
              onNo={close}
              onYes={() => {
                close();
                retry.forget();
                clear.retry();
              }}
            />
          )}
        </div>
      </div>
      {withoutRecord && <p className="text-xs text-muted-foreground">{withoutRecord}</p>}
      {usage?.clearPending && (
        <ClearPendingNotice
          retry={{
            ...retry,
            retry: () => {
              clear.forget();
              retry.retry();
            },
          }}
        />
      )}
      {clear.error && <ClearFailure clear={clear} onTryAgain={ask} />}
    </div>
  );
}
