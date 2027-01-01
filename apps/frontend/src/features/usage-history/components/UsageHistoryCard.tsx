import { useQueryClient } from "@tanstack/react-query";
import { useEffect, useRef, useState, type ReactNode } from "react";
import { TriangleAlert } from "lucide-react";
import { QueryErrorAlert } from "@/common/QueryErrorAlert";
import { showToast } from "@/common/toast";
import { Alert, AlertDescription } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { InlineConfirm } from "@/components/ui/inline-confirm";
import { Skeleton } from "@/components/ui/skeleton";
import { Switch } from "@/components/ui/switch";
import { SettingsCard, SettingsRow } from "@/features/settings/components/SettingsCard";
import { toApiError } from "@/infrastructure/api";
import {
  consentKey,
  useUsageHistory,
  useUsageHistoryConsent,
  type ConsentAnswer,
  type UsageHistoryConsent,
} from "../api";
import {
  COPIES_STAY,
  EARLIER_PERMISSION_IDS,
  earlierPermissionText,
  folderNotices,
  heldNamesText,
  keptRecordNotice,
  historyConfirmation,
  lostRecordNotice,
  lostRemovalConfirmation,
  namesConfirmation,
  offersWithdraw,
  restoreSteps,
  STATE_WORDS,
} from "../cardRules";
import { usageHistoryErrorText } from "../codeTexts";
import { cannotCheckReasons, noticeLines, type ConsentProblem } from "../consentProblem";
import { useClearRetry, type ClearRetryState } from "../useClearRetry";
import { useAnswerConsent } from "../useUsageHistoryActions";
import { ClearHistoryRow } from "./ClearHistoryRow";
import { ClearOutcome } from "./ClearPendingNotice";
import { ConsentCardDialog } from "./ConsentCardDialog";
import { ConsentPromptProblem } from "./ConsentPromptProblem";
import { ExportHistoryRow } from "./ExportHistoryRow";
import { LostRecordNotice } from "./LostRecordNotice";
import { PROJECT_KEY_REASON_ID, ProjectKeyRow } from "./ProjectKeyRow";
import { UsageHistoryStorage } from "./UsageHistoryStorage";

type Kind = ConsentAnswer["kind"];

/** What a switch does from where it stands. */
const SWITCH_ON = "Switching on shows the text to read first.";
const SWITCH_OFF: Record<Kind, string> = {
  "usage-history": "Switching off deletes the stored history, after a confirmation.",
  "agent-names": "Switching off deletes the stored names, after a confirmation.",
};

/** Which confirmation is open. "history" serves both the switch and "Withdraw and delete". */
type Confirming = "history" | "names" | "held-names" | "lost";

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

/** The notices of the server that this card shows elsewhere: in the row of a kind, beside the delete actions and the
 * project key, or on their own. */
const SHOWN_ELSEWHERE = new Set([
  "stored-without-record",
  "not-while-paused",
  "record-lost",
  "names-record-lost",
  ...EARLIER_PERMISSION_IDS,
]);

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

interface RowsProps {
  consent: UsageHistoryConsent;
  /** The consent view is being read again. */
  refreshing: boolean;
  clear: ClearRetryState;
  retry: ClearRetryState;
}

const Rows = ({ consent, refreshing, clear, retry }: RowsProps) => {
  const usage = useUsageHistory();
  const { mutate, isPending } = useAnswerConsent();
  const [confirming, setConfirming] = useState<Confirming | null>(null);
  const [opened, setOpened] = useState<{ kind: Kind; opener: HTMLElement; afterKeep: HTMLElement | null } | null>(null);
  const [failure, setFailure] = useState<{ kind: Kind; problem: ConsentProblem } | null>(null);
  // The control that opened a confirmation: the focus returns to it.
  const opener = useRef<HTMLElement | null>(null);
  // Where the focus may go once a withdrawal is on screen: the button that asked for it can be gone by then.
  const focusAfter = useRef<(() => HTMLElement | null)[] | null>(null);
  const settled = !isPending && !usage.isFetching && !refreshing;

  useEffect(() => {
    const targets = focusAfter.current;
    if (!targets || !settled) return;
    focusAfter.current = null;
    const active = document.activeElement;
    if (active && active !== document.body && !active.matches(":disabled")) return;
    targets
      .map((target) => target())
      .find((element) => element?.isConnected && !element.matches(":disabled"))
      ?.focus();
  });

  if (usage.isPending) return <Loading />;

  const { ownSessions } = consent;
  const history = consent.usageHistory.state;
  const historyOn = history === "given";
  const namesOn = consent.agentNames.state === "given";
  // While a folder is raised and cannot be checked, a give is refused; a withdrawal never is.
  const blocked = ownSessions.flagRaised && !ownSessions.confirmable;
  // The reason itself stands in the warning above the rows; a disabled switch only points at it.
  // A record that is kept but cannot be used refuses a give too (#924), so no text is promised.
  const recordKept = keptRecordNotice(consent) !== undefined;
  const blockedReason =
    recordKept || (blocked && cannotCheckReasons(consent).length > 0) ? "See the warning above." : "";
  const historyReason = historyOn ? "" : blockedReason;
  const namesReason = namesOn ? "" : historyOn || recordKept ? blockedReason : "Switch usage history on first.";
  const switchOn = recordKept ? "" : SWITCH_ON;
  const namesHeld = !namesOn && usage.data?.summary?.namesHeld === true;
  // With a new text the permission for names can be taken back on its own, also when no name is stored.
  const offersDeleteNames =
    namesHeld || consent.agentNames.state === "new-text-pending" || consent.agentNames.state === "new-text-declined";
  const notices = ownSessions.notices.filter((notice) => !SHOWN_ELSEWHERE.has(notice.id));
  const canResume = notices.some((notice) => notice.id === "resume");
  const folders = folderNotices(usage.data);
  const serverText = (id: string) => ownSessions.notices.find((notice) => notice.id === id)?.text;
  const lost = lostRecordNotice(consent);
  const lostGiveReason = lost?.kind === "agent-names" ? namesReason : historyReason;

  const withdraw = (kind: Kind) => {
    setFailure(null);
    const from = opener.current;
    mutate(
      { kind, action: "withdraw", surface: "settings" },
      {
        onSettled: () => {
          focusAfter.current = [
            () => from,
            () => document.getElementById(SWITCH_IDS[kind]),
            () => document.getElementById(SWITCH_IDS["usage-history"]),
            () => document.getElementById(CARD_ID),
          ];
        },
        onSuccess: () => showToast("success", DELETED[kind]),
        onError: (error) => {
          const failed = toApiError(error);
          const message = usageHistoryErrorText(failed);
          // The withdrawal is recorded: Clear or the next start finishes it, so there is nothing to try again here.
          const problem: ConsentProblem =
            failed.code === "withdrawal-not-finished"
              ? { kind: "ask-again", message }
              : { kind: "failed", action: "withdraw", message };
          setFailure({ kind, problem });
        },
      },
    );
  };

  const afterNewKey = (button: HTMLElement | null) => {
    focusAfter.current = [
      () => button,
      () => document.getElementById(PROJECT_KEY_REASON_ID),
      () => document.getElementById(CARD_ID),
    ];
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

  const confirmation = (of: Confirming, kind: Kind, question: string, align?: "start") =>
    confirming === of && (
      <InlineConfirm
        align={align}
        question={question}
        // The question of a removal after a lost record says it itself.
        note={of === "lost" ? undefined : COPIES_STAY}
        yes="Yes, delete"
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
          lines={noticeLines(consent, notices)}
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
      {lost && (
        <LostRecordNotice
          title={lost.title}
          text={lost.text}
          removeLabel={lost.kind === "usage-history" ? "Remove stored data" : "Remove stored names"}
          disabled={isPending}
          giveReason={lostGiveReason}
          restoreText={restoreSteps(usage.data, history)}
          onRemove={(control) => ask("lost", control)}
          onGive={(control) => openText(lost.kind, control)}
        >
          {confirmation("lost", lost.kind, lostRemovalConfirmation(lost.kind, usage.data, history), "start")}
        </LostRecordNotice>
      )}
      <KindRow
        id={SWITCH_IDS["usage-history"]}
        title="Keep usage history"
        description={[
          STATE_WORDS[history],
          earlierPermissionText(consent, "usage-history") ?? "",
          historyOn ? SWITCH_OFF["usage-history"] : switchOn,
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
        {confirmation("history", "usage-history", historyConfirmation(usage.data, namesOn || namesHeld))}
      </KindRow>
      <KindRow
        id={SWITCH_IDS["agent-names"]}
        title="Keep names of subagents, skills and plugins"
        description={[
          STATE_WORDS[consent.agentNames.state],
          earlierPermissionText(consent, "agent-names") ?? "",
          namesOn ? SWITCH_OFF["agent-names"] : switchOn,
          namesReason,
          namesHeld ? heldNamesText(usage.data, history === "withdrawn", consent.agentNames.state === "withdrawn") : "",
        ]}
        checked={namesOn}
        disabled={isPending || namesReason !== ""}
        onToggle={(control) => toggle("agent-names", namesOn, control)}
      >
        {offersDeleteNames && (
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
      <UsageHistoryStorage usage={usage.data} withdrawn={history === "withdrawn"} />
      <ClearHistoryRow
        usage={usage.data}
        clear={clear}
        retry={retry}
        withoutRecord={lost?.kind === "usage-history" ? undefined : serverText("stored-without-record")}
      />
      <ExportHistoryRow />
      {usage.data && (
        <ProjectKeyRow usage={usage.data} notWhilePaused={serverText("not-while-paused")} onSettled={afterNewKey} />
      )}
      {opened && <ConsentCardDialog {...opened} onClose={() => setOpened(null)} />}
    </SettingsCard>
  );
};

/** The consent view can change with a Clear, so it is read again after each answer to one (#555). */
const useConsentRefresh = ({ result, error }: ClearRetryState) => {
  const queryClient = useQueryClient();
  useEffect(() => {
    if (result || (error && !error.unreachable)) void queryClient.invalidateQueries({ queryKey: consentKey });
  }, [result, error, queryClient]);
};

/**
 * The "Usage history" card of Settings (#555): what is kept, in words and switches, what is stored, the Clear, the
 * export and the project key. A
 * switch never saves on its own: on shows the text to read first, off asks a confirmation.
 */
export const UsageHistoryCard = () => {
  const consent = useUsageHistoryConsent();
  const usage = useUsageHistory();
  // Above the rows: a Clear loads them again, and its answer has to outlive that.
  const clear = useClearRetry();
  const retry = useClearRetry();
  useConsentRefresh(clear);
  useConsentRefresh(retry);

  // A link to #usage-history brings the card into view once it has its data, and not again when it loads again.
  const ready = consent.data !== undefined && !usage.isPending;
  const scrolled = useRef(false);
  useEffect(() => {
    if (!ready || scrolled.current) return;
    scrolled.current = true;
    if (window.location.hash === `#${CARD_ID}`) document.getElementById(CARD_ID)?.scrollIntoView();
  }, [ready]);

  const notice = usage.isPending ? "loading" : usage.data?.clearPending ? "shown" : "gone";
  const historyKept = consent.data?.usageHistory.state === "given";

  return (
    <div id={CARD_ID} tabIndex={-1} className="space-y-3">
      {consent.data ? (
        <Rows consent={consent.data} refreshing={consent.isFetching} clear={clear} retry={retry} />
      ) : consent.isError ? (
        <QueryErrorAlert
          title="Could not load the usage history settings"
          error={consent.error}
          onRetry={() => void consent.refetch()}
        />
      ) : (
        <Loading />
      )}
      {/* A first Clear that failed is said by its row, so only its success is an outcome here. */}
      <ClearOutcome retry={{ ...clear, error: undefined }} notice={notice} historyKept={historyKept} />
      <ClearOutcome retry={retry} notice={notice} historyKept={historyKept} />
    </div>
  );
};
