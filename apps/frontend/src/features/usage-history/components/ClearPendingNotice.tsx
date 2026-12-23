import { CircleCheck, Info, TriangleAlert } from "lucide-react";
import { useEffect, useId, useRef } from "react";
import { Alert, AlertDescription } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import type { ApiError } from "@/infrastructure/api";
import { useUsageHistory, type ClearResult } from "../api";
import type { ClearRetryState } from "../useClearRetry";

/** The words come from the `code` of the answer (docs/api-contract.md), never from its developer text. */
const reason = (error: ApiError): string => {
  switch (error.code) {
    case "clear-not-finished":
      return "The Clear did not finish again.";
    case "withdrawal-not-finished":
      return "Your permission is withdrawn, but deleting the stored history did not finish. The next start of Session Insights finishes it.";
    case "clear-failed":
      return "Nothing was cleared, because a file could not be changed.";
    default:
      // No answer at all, or a 401: the client's own message says what to do.
      return error.status === null || error.status === 401 ? error.message : "Session Insights reported an error.";
  }
};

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
          Delete everything in it,{" "}
          <strong>
            except <code className="font-mono">cleared.json</code> and <code className="font-mono">salt.json</code>
          </strong>
          , and keep the folder itself. <code className="font-mono">cleared.json</code> makes sure that what you cleared
          does not come back. <code className="font-mono">salt.json</code> keeps the history of a project together. If
          one of the two is not there, go on.
        </li>
        <li>Leave the files outside this folder alone, and empty the Recycle Bin.</li>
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
 * A Clear that did not finish (#70), for the Trends page and the usage history card of Settings. The host calls
 * `useClearRetry`, shows this while `clearPending` is true, and shows `ClearResultAlert` once `result` is set.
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
        <p>
          The Clear is not finished, so no figures are shown. A file could not be changed or deleted; another program
          may have it open.
        </p>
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
          <span id={warningId} className="text-muted-foreground">
            This also clears usage since your last try.
          </span>
        </div>
        {error && <p>{reason(error)}</p>}
        {error?.code === "clear-not-finished" && <HandSteps />}
      </AlertDescription>
    </Alert>
  );
};

/** What "Try again" did. The host keeps it while the page is open; it takes the focus of the button that is gone. */
export const ClearResultAlert = ({ result }: { result: ClearResult }) => {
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
            <p>If no new history appears, restart Session Insights.</p>
          </>
        )}
      </AlertDescription>
    </Alert>
  );
};
