import { useEffect, useId, useRef, useState, type ReactNode } from "react";
import { TriangleAlert } from "lucide-react";
import { QueryErrorAlert } from "@/common/QueryErrorAlert";
import { showToast } from "@/common/toast";
import { Alert, AlertDescription } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { Switch } from "@/components/ui/switch";
import { SettingsCard, SettingsRow } from "@/features/settings/components/SettingsCard";
import { toApiError } from "@/infrastructure/api";
import { useUsageHistory, useUsageHistoryConsent, type ConsentAnswer, type UsageHistoryConsent } from "../api";
import {
  folderNotices,
  heldNamesText,
  historyConfirmation,
  namesConfirmation,
  offersWithdraw,
  STATE_WORDS,
} from "../cardRules";
import { usageHistoryErrorText } from "../codeTexts";
import { cannotCheckReasons, type ConsentProblem } from "../consentProblem";
import { useAnswerConsent } from "../useUsageHistoryActions";
import { ConsentCardDialog } from "./ConsentCardDialog";
import { ConsentPromptProblem } from "./ConsentPromptProblem";

type Kind = ConsentAnswer["kind"];

/** Which confirmation is open. "history" serves both the switch and "Withdraw and delete". */
type Confirming = "history" | "names" | "held-names";

const CARD_ID = "usage-history";

const SWITCH_IDS: Record<Kind, string> = {
  "usage-history": "usage-history-switch",
  "agent-names": "usage-history-names",
};

const DELETED: Record<Kind, string> = {
  "usage-history": "Usage history is off and the stored history is deleted.",
  "agent-names": "Stored names are deleted.",
};

const Loading = () => <Skeleton className="h-20 w-full" role="status" aria-label="Loading usage history" />;

/** The inline confirmation of a withdrawal (patterns.md, "Destructive actions"). */
const Confirm = ({ question, onYes, onNo }: { question: string; onYes: () => void; onNo: () => void }) => {
  const questionId = useId();
  return (
    <div
      className="flex max-w-xs flex-col items-end gap-2 text-right"
      onKeyDown={(event) => {
        if (event.key === "Escape") onNo();
      }}
    >
      <p id={questionId} className="text-xs">
        {question}
      </p>
      <div className="flex gap-2">
        <Button autoFocus size="sm" variant="destructive" aria-describedby={questionId} onClick={onYes}>
          Yes, delete
        </Button>
        <Button size="sm" variant="outline" onClick={onNo}>
          No
        </Button>
      </div>
    </div>
  );
};

/** The notices of the server that this card shows elsewhere: beside the delete actions and the project key. */
const SHOWN_ELSEWHERE = new Set(["stored-without-record", "not-while-paused"]);
/** The notices that are the reason of a disabled switch. */
const CANNOT_CHECK_IDS = new Set(["cannot-switch-on", "cannot-check"]);

/** One warning on the card, with at most one action. It is part of the page, so it is a note and not announced. */
const Notice = ({ lines, action }: { lines: string[]; action?: ReactNode }) => (
  <div className="px-3 py-2.5">
    <Alert variant="warning" role="note" className={action ? "flex items-center gap-3" : undefined}>
      <TriangleAlert aria-hidden="true" />
      <AlertDescription className="flex-1">
        {lines.map((line) => (
          <p key={line}>{line}</p>
        ))}
      </AlertDescription>
      {action}
    </Alert>
  </div>
);

interface KindRowProps {
  id: string;
  title: string;
  /** The sentences under the title; empty ones are left out. */
  description: string[];
  checked: boolean;
  disabled: boolean;
  onToggle: (control: HTMLElement) => void;
  children: ReactNode;
}

/** A settings row with the switch of one kind of consent and what stands under it. */
const KindRow = ({ id, title, description, checked, disabled, onToggle, children }: KindRowProps) => (
  <SettingsRow controlId={id} title={title} description={description.filter(Boolean).join(" ")}>
    <div className="flex flex-col items-end gap-2">
      <Switch
        id={id}
        aria-describedby={`${id}-description`}
        checked={checked}
        disabled={disabled}
        onClick={(event) => onToggle(event.currentTarget)}
      />
      {children}
    </div>
  </SettingsRow>
);

const Rows = ({ consent }: { consent: UsageHistoryConsent }) => {
  const usage = useUsageHistory();
  const { mutate, isPending } = useAnswerConsent();
  const [confirming, setConfirming] = useState<Confirming | null>(null);
  const [opened, setOpened] = useState<{ kind: Kind; opener: HTMLElement; afterKeep: HTMLElement | null } | null>(null);
  const [failure, setFailure] = useState<{ kind: Kind; problem: ConsentProblem } | null>(null);
  // The control that opened a confirmation: the focus returns to it.
  const opener = useRef<HTMLElement | null>(null);

  if (usage.isPending) return <Loading />;

  const { ownSessions } = consent;
  const history = consent.usageHistory.state;
  const historyOn = history === "given";
  const namesOn = consent.agentNames.state === "given";
  // While a folder is raised and cannot be checked, a give is refused; a withdrawal never is.
  const blocked = ownSessions.flagRaised && !ownSessions.confirmable;
  const blockedReason = blocked ? cannotCheckReasons(consent).join(" ") : "";
  const historyReason = historyOn ? "" : blockedReason;
  const namesReason = namesOn ? "" : historyOn ? blockedReason : "Switch usage history on first.";
  const namesHeld = !namesOn && usage.data?.summary?.namesHeld === true;
  // Said once: where a disabled switch already gives the reason, it is not repeated as a notice.
  const reasonInRow = blocked && (historyReason !== "" || namesReason === blockedReason);
  const notices = ownSessions.notices.filter(
    (notice) => !SHOWN_ELSEWHERE.has(notice.id) && !(reasonInRow && CANNOT_CHECK_IDS.has(notice.id)),
  );
  const canResume = notices.some((notice) => notice.id === "resume");
  const folders = folderNotices(usage.data);

  const withdraw = (kind: Kind) => {
    setFailure(null);
    mutate(
      { kind, action: "withdraw", surface: "settings" },
      {
        onSuccess: () => showToast("success", DELETED[kind]),
        onError: (error) => {
          const failed = toApiError(error);
          const message = usageHistoryErrorText(failed);
          // The next start finishes this one, so there is nothing to try again.
          const problem: ConsentProblem =
            failed.code === "withdrawal-not-finished"
              ? { kind: "ask-again", message }
              : { kind: "failed", action: "withdraw", message };
          setFailure({ kind, problem });
        },
      },
    );
  };

  const ask = (of: Confirming, control: HTMLElement) => {
    opener.current = control;
    setFailure(null);
    setConfirming(of);
  };

  const openText = (kind: Kind, control: HTMLElement) => {
    setFailure(null);
    setConfirming(null);
    // "Resume" is gone once the pause is over, so a Keep leaves the focus on the switch of that kind.
    setOpened({ kind, opener: control, afterKeep: document.getElementById(SWITCH_IDS[kind]) });
  };

  const toggle = (kind: Kind, isOn: boolean, control: HTMLElement) => {
    if (isOn) ask(kind === "usage-history" ? "history" : "names", control);
    else openText(kind, control);
  };

  const closeConfirmation = () => {
    setConfirming(null);
    opener.current?.focus();
  };

  const confirmation = (of: Confirming, kind: Kind, question: string) =>
    confirming === of && (
      <Confirm
        question={question}
        onNo={closeConfirmation}
        onYes={() => {
          closeConfirmation();
          withdraw(kind);
        }}
      />
    );

  return (
    <SettingsCard title="Usage history">
      {usage.isError && !usage.data && (
        <QueryErrorAlert
          title="Could not load the stored usage history"
          error={usage.error}
          onRetry={() => void usage.refetch()}
        />
      )}
      {notices.length > 0 && (
        <Notice
          lines={notices.map((notice) => notice.text)}
          action={
            canResume && (
              <Button
                variant="outline"
                disabled={isPending}
                onClick={(event) => openText("usage-history", event.currentTarget)}
              >
                Resume
              </Button>
            )
          }
        />
      )}
      {folders.length > 0 && <Notice lines={folders} />}
      <KindRow
        id={SWITCH_IDS["usage-history"]}
        title="Keep usage history"
        description={[
          STATE_WORDS[history],
          "Switching on shows the text to read first. Switching off deletes the stored history, after a confirmation.",
          historyReason,
        ]}
        checked={historyOn}
        disabled={isPending || historyReason !== ""}
        onToggle={(control) => toggle("usage-history", historyOn, control)}
      >
        {offersWithdraw(history, usage.data) && (
          <Button variant="outline" disabled={isPending} onClick={(event) => ask("history", event.currentTarget)}>
            Withdraw and delete
          </Button>
        )}
        {confirmation("history", "usage-history", historyConfirmation(usage.data))}
      </KindRow>
      <KindRow
        id={SWITCH_IDS["agent-names"]}
        title="Keep names of agents, skills and plugins"
        description={[
          STATE_WORDS[consent.agentNames.state],
          "Switching on shows the text to read first. Switching off deletes the stored names, after a confirmation.",
          namesReason,
          namesHeld ? heldNamesText(usage.data) : "",
        ]}
        checked={namesOn}
        disabled={isPending || namesReason !== ""}
        onToggle={(control) => toggle("agent-names", namesOn, control)}
      >
        {namesHeld && (
          <Button variant="outline" disabled={isPending} onClick={(event) => ask("held-names", event.currentTarget)}>
            Delete names
          </Button>
        )}
        {confirmation("names", "agent-names", namesConfirmation(usage.data))}
        {confirmation("held-names", "agent-names", namesConfirmation(usage.data))}
      </KindRow>
      {failure && (
        <div className="px-3 py-2.5">
          <ConsentPromptProblem problem={failure.problem} busy={isPending} onTryAgain={() => withdraw(failure.kind)} />
        </div>
      )}
      {opened && <ConsentCardDialog {...opened} onClose={() => setOpened(null)} />}
    </SettingsCard>
  );
};

/**
 * The "Usage history" card of Settings (#555): what is kept, in words and switches. A switch never saves on its own: on
 * shows the text to read first, off asks a confirmation.
 */
export const UsageHistoryCard = () => {
  const consent = useUsageHistoryConsent();
  const usage = useUsageHistory();

  // A link to #usage-history brings the card into view once it has its data.
  const ready = consent.data !== undefined && !usage.isPending;
  useEffect(() => {
    if (ready && window.location.hash === `#${CARD_ID}`) document.getElementById(CARD_ID)?.scrollIntoView();
  }, [ready]);

  return (
    <div id={CARD_ID}>
      {consent.data ? (
        <Rows consent={consent.data} />
      ) : consent.isError ? (
        <QueryErrorAlert
          title="Could not load the usage history settings"
          error={consent.error}
          onRetry={() => void consent.refetch()}
        />
      ) : (
        <Loading />
      )}
    </div>
  );
};
