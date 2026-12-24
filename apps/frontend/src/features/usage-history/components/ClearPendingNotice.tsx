import { CircleAlert, CircleCheck, Info, TriangleAlert } from "lucide-react";
import { useEffect, useId, useRef, useState } from "react";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import type { ApiError } from "@/infrastructure/api";
import { useUsageHistory, type ClearResult } from "../api";
import { usageHistoryErrorText } from "../codeTexts";
import type { ClearRetryState } from "../useClearRetry";

/** The words come from the `code` of the answer (docs/api-contract.md), never from its developer text. */
const reason = (error: ApiError): string =>
  // After "Try again" the Clear is *still* not finished.
  error.code === "clear-not-finished" ? "The Clear still did not finish." : usageHistoryErrorText(error);

/** `<data folder>\snapshots`, with the separator the folder itself uses. */
const snapshotsFolder = (dataFolder: string): string => {
  const separator = dataFolder.includes("\\") ? "\\" : "/";
  return `${dataFolder.replace(/[\\/]+$/, "")}${separator}snapshots`;
};

/** The steps by hand. Only here is the data folder asked and shown. */
const HandSteps = () => {
  const dataFolder = useUsageHistory().data?.dataFolder;

  return (
    <div className="mt-2 space-y-2">
      <h2 className="font-semibold">Delete the files yourself</h2>
      <ol className="list-decimal space-y-1 pl-5">
        <li>
          Close programs that may have the files open, such as an editor. Pause your sync or backup program. Close a
          second Session Insights.
        </li>
        <li>
          {dataFolder ? (
            <>
              Open the folder <code className="font-mono break-all">{snapshotsFolder(dataFolder)}</code>.
            </>
          ) : (
            <>
              Open the <code className="font-mono">snapshots</code> folder in the data folder of Session Insights.
            </>
          )}
        </li>
        <li>
          <strong>Delete only the app&apos;s own files:</strong> <code className="font-mono">index.json</code>,{" "}
          <code className="font-mono">write-pending.json</code>, <code className="font-mono">replace-pending.json</code>{" "}
          and files named by year and month, such as <code className="font-mono">2026-01.jsonl</code>. In the{" "}
          <code className="font-mono">names</code> folder inside it, delete only the files named by year and month. Also
          delete any of these that ends in <code className="font-mono">.tmp</code>, and{" "}
          <code className="font-mono">salt.json.tmp</code> and <code className="font-mono">cleared.json.tmp</code>.
        </li>
        <li>
          <strong>
            Keep <code className="font-mono">cleared.json</code> and <code className="font-mono">salt.json</code>
          </strong>
          , and keep the folder itself. <code className="font-mono">cleared.json</code> makes sure that what you cleared
          does not come back. <code className="font-mono">salt.json</code> keeps the history of a project together. If
          one of the two is not there, go on. Leave every other file and folder alone, also a file you made or put there
          yourself under one of these names. Leave the files outside this folder alone, and empty the Recycle Bin.
        </li>
        <li>
          Choose Try again. That finishes the Clear, and also clears usage since your last try. Restarting Session
          Insights finishes it too, and keeps that usage.
        </li>
      </ol>
      <p>Copies made by a sync or backup program are not removed. Remove those in that program.</p>
    </div>
  );
};

/**
 * A Clear that did not finish (#70), for the Trends page and the usage history card of Settings. The contract of the host:
 * call `useClearRetry` above every state that replaces the notice; render this only while `clearPending` is true; and
 * render `ClearOutcome` always, outside those states, so that no answer of "Try again" gets lost with the notice.
 */
export const ClearPendingNotice = ({ retry }: { retry: ClearRetryState }) => {
  const warningId = useId();
  const button = useRef<HTMLButtonElement>(null);
  const { error } = retry;

  // The reset after a failed try replaces the notice for a moment, and the focused button with it.
  const failed = useRef(error !== undefined);
  useEffect(() => {
    if (failed.current && document.activeElement === document.body) button.current?.focus();
  }, []);

  return (
    <Alert variant="warning">
      <TriangleAlert aria-hidden="true" />
      <AlertDescription className="text-foreground">
        <p className="font-semibold">The Clear is not finished, so no figures are shown.</p>
        <p>A file could not be changed or deleted; another program may have it open.</p>
        <div className="mt-1 flex flex-wrap items-center gap-x-3 gap-y-1">
          <Button
            ref={button}
            type="button"
            variant="outline"
            size="sm"
            state={retry.busy ? "busy" : "idle"}
            aria-describedby={warningId}
            onClick={retry.retry}
          >
            Try again
          </Button>
          <span id={warningId}>This also clears usage since your last try.</span>
        </div>
        {error && <p>{reason(error)}</p>}
        {error?.code === "clear-not-finished" && <HandSteps />}
      </AlertDescription>
    </Alert>
  );
};

const ClearResultAlert = ({ result, historyKept }: { result: ClearResult; historyKept: boolean }) => {
  const alert = useRef<HTMLDivElement>(null);
  useEffect(() => alert.current?.focus(), []);
  const nothing = result === "nothing-to-clear";

  return (
    <Alert ref={alert} role="status" tabIndex={-1} variant={nothing ? "info" : "success"}>
      {nothing ? <Info aria-hidden="true" /> : <CircleCheck aria-hidden="true" />}
      <AlertDescription className="text-foreground">
        {nothing ? (
          <p>There was nothing to clear.</p>
        ) : (
          <>
            <p>Your usage history is cleared.</p>
            {historyKept && <p>If no new history appears, restart Session Insights.</p>}
          </>
        )}
      </AlertDescription>
    </Alert>
  );
};

/** A failed try whose answer itself took the notice away: the state on disk was newer than the page. */
const ClearFailureAlert = ({ error }: { error: ApiError }) => {
  const alert = useRef<HTMLDivElement>(null);
  useEffect(() => alert.current?.focus(), []);

  return (
    <Alert ref={alert} role="status" tabIndex={-1} variant="destructive">
      <CircleAlert aria-hidden="true" />
      <AlertTitle>{error.unreachable ? "No answer to Try again." : "Try again did not finish."}</AlertTitle>
      <AlertDescription>
        <p>{reason(error)}</p>
      </AlertDescription>
    </Alert>
  );
};

/**
 * What "Try again" did, for as long as the host's page is open; it takes the focus of the button that is gone. `notice`
 * says whether `ClearPendingNotice` is on screen, or `loading` while that is not known. `historyKept` is whether new
 * history is being stored (`usageHistory` is `given`).
 */
export const ClearOutcome = ({
  retry,
  notice,
  historyKept,
}: {
  retry: ClearRetryState;
  notice: "shown" | "gone" | "loading";
  historyKept: boolean;
}) => {
  // While the host loads again, the last known answer counts: an alert that is on screen stays, and keeps its place.
  const [gone, setGone] = useState(notice === "gone");
  if (notice !== "loading" && gone !== (notice === "gone")) setGone(notice === "gone");

  const { result, error, forget } = retry;
  // Once the notice has been on screen with a failure, that failure is the notice's: when the notice then goes, the
  // Clear was finished by something else, and the failure is no longer true.
  const [noticed, setNoticed] = useState<ApiError>();
  if (notice === "shown" && error && noticed !== error) setNoticed(error);
  const stale = error !== undefined && noticed === error && notice === "gone";
  // A success followed by a notice belongs to an earlier Clear.
  const superseded = result !== undefined && notice === "shown";
  useEffect(() => {
    if (stale || superseded) forget();
  }, [stale, superseded, forget]);

  if (result) return superseded ? null : <ClearResultAlert result={result} historyKept={historyKept} />;
  return error && gone && !stale ? <ClearFailureAlert error={error} /> : null;
};
