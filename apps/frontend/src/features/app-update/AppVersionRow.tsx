import { Lock, OctagonAlert } from "lucide-react";
import { useEffect, useState } from "react";
import { Button } from "@/components/ui/button";
import { showToast } from "@/common/toast";
import { toastApiError } from "@/common/toastApiError";
import { isApiError } from "@/infrastructure/api";
import { formatTime } from "@/lib/format";
import { reloadPage } from "@/lib/reloadPage";
import { SettingsRow } from "@/features/settings/components/SettingsCard";
import { appUpdateErrorText } from "./api";
import { describeCheck, type CheckOutcome } from "./checkOutcome";
import { useAnnounceUpdateRestart } from "@/common/updateRestart/updateRestartContext";
import { useAppUpdate, useCheckAppUpdate, useStartAppUpdate, useUpdateReconnect } from "./hooks";
import { rememberUpdate, takeUpdateNotice } from "./updatedNotice";

/** What the row is doing. `starting` is the request, `reconnecting` the wait for the new version. */
type Phase = "idle" | "confirming" | "starting" | "reconnecting";

const Line = ({ children }: { children: React.ReactNode }) => <span className="block">{children}</span>;

/**
 * The Version row of Settings → About and diagnostics (#479, ADR-0024): the installed version always, the last check,
 * "Check for updates" with its outcome next to it, and "Update to vX.Y.Z" behind an inline confirmation. A refusal by the
 * server takes the place of the button; there is no way to go on anyway.
 */
export const AppVersionRow = () => {
  const query = useAppUpdate();
  const check = useCheckAppUpdate();
  const start = useStartAppUpdate();
  const [phase, setPhase] = useState<Phase>("idle");
  const [outcome, setOutcome] = useState<CheckOutcome | null>(null);
  const [refusal, setRefusal] = useState<string | null>(null);
  // The installed version and the tag at the moment the user confirmed. The polled state changes when the new server
  // answers, so it cannot be the baseline for "the version changed".
  const [started, setStarted] = useState<{ from: string; tag: string } | null>(null);
  const reconnect = useUpdateReconnect(phase === "reconnecting", started?.from ?? null);

  // The other cards on the page may show the calm state while exactly this wait runs, and not a moment longer.
  useAnnounceUpdateRestart(phase === "reconnecting" && started !== null && reconnect.status === "waiting");

  useEffect(() => {
    const version = takeUpdateNotice();
    if (version) showToast("success", `Updated to v${version}`);
  }, []);

  const updatedVersion = reconnect.status === "updated" ? reconnect.version : null;
  useEffect(() => {
    if (updatedVersion === null) return;
    rememberUpdate(updatedVersion);
    reloadPage();
  }, [updatedVersion]);

  // The Home banner links here with #version: once the row has its data, bring it into view.
  const ready = query.data !== undefined;
  useEffect(() => {
    if (ready && window.location.hash === "#version") document.getElementById("version")?.scrollIntoView();
  }, [ready]);

  if (query.isPending) {
    return (
      <div id="version">
        <SettingsRow title="Version" description="Reading the installed version…">
          <span />
        </SettingsRow>
      </div>
    );
  }
  if (!query.data) {
    return (
      <div id="version">
        <SettingsRow title="Version" description="Could not read the version. Session Insights did not answer.">
          <Button variant="outline" onClick={() => void query.refetch()}>
            Try again
          </Button>
        </SettingsRow>
      </div>
    );
  }

  const state = query.data;
  const errorText = appUpdateErrorText(state.error);
  const tag = state.latestTag;

  const runCheck = () => {
    setRefusal(null);
    setOutcome(null);
    check.mutate(undefined, {
      onSuccess: (result) => setOutcome(describeCheck(result)),
      onError: (error) =>
        setOutcome({ tone: "error", text: isApiError(error) ? (error.detail ?? error.title) : "The check failed." }),
    });
  };

  const confirmUpdate = () => {
    if (!tag) return;
    // The confirmation is replaced at once, so a double click cannot send a second request.
    setStarted({ from: state.currentVersion, tag });
    setPhase("starting");
    start.mutate(tag, {
      onSuccess: () => setPhase("reconnecting"),
      onError: (error) => {
        setPhase("idle");
        if (isApiError(error, 409)) {
          setRefusal(error.detail ?? error.title);
          void query.refetch();
        } else {
          toastApiError(error, "Could not start the update");
        }
      },
    });
  };

  const description = (
    <>
      <Line>Installed version: {state.currentVersion}</Line>
      {state.latestVersion && <Line>Latest version: {state.latestVersion}</Line>}
      {state.checkedAt && <Line>Last checked at {formatTime(state.checkedAt)}.</Line>}
      {errorText && <Line>{errorText}</Line>}
    </>
  );

  return (
    <div id="version">
      <SettingsRow title="Version" description={description}>
        {state.canUpdate && (
          <div className="flex flex-col items-end gap-2">
            {phase === "reconnecting" || phase === "starting" ? (
              <>
                <Button variant="outline" state="busy" disabled>
                  Updating to {started?.tag ?? tag}…
                </Button>
                <ReconnectStatus
                  reconnect={reconnect}
                  onTryAgain={() => {
                    setPhase("idle");
                    void query.refetch();
                  }}
                />
              </>
            ) : phase === "confirming" ? (
              <div
                className="flex max-w-xs flex-col items-end gap-2 text-right"
                onKeyDown={(event) => {
                  if (event.key === "Escape") setPhase("idle");
                }}
              >
                <p id="update-confirm" className="text-xs">
                  Session Insights stops, installs {tag} and starts again. The dashboard is unavailable for a few
                  minutes. Update now?
                </p>
                <div className="flex gap-2">
                  <Button autoFocus size="sm" aria-describedby="update-confirm" onClick={confirmUpdate}>
                    Yes, update
                  </Button>
                  <Button size="sm" variant="outline" onClick={() => setPhase("idle")}>
                    No
                  </Button>
                </div>
              </div>
            ) : (
              <>
                <div className="flex gap-2">
                  <Button variant="outline" state={check.isPending ? "busy" : "idle"} onClick={runCheck}>
                    Check for updates
                  </Button>
                  {state.available && tag && !refusal && (
                    <Button onClick={() => setPhase("confirming")}>Update to {tag}</Button>
                  )}
                </div>
                {refusal && (
                  <p className="flex max-w-xs items-start gap-1.5 text-right text-xs" role="status">
                    <Lock aria-hidden className="mt-0.5 size-3.5 shrink-0" />
                    {refusal}
                  </p>
                )}
                {outcome && (
                  <p
                    className={
                      outcome.tone === "error"
                        ? "flex max-w-xs items-start gap-1.5 text-right text-xs text-destructive"
                        : "max-w-xs text-right text-xs"
                    }
                    role="status"
                  >
                    {outcome.tone === "error" && <OctagonAlert aria-hidden className="mt-0.5 size-3.5 shrink-0" />}
                    {outcome.text}
                  </p>
                )}
              </>
            )}
          </div>
        )}
      </SettingsRow>
    </div>
  );
};

const ReconnectStatus = ({
  reconnect,
  onTryAgain,
}: {
  reconnect: ReturnType<typeof useUpdateReconnect>;
  onTryAgain: () => void;
}) => {
  if (reconnect.status === "unreachable" || reconnect.status === "same-version") {
    return (
      <div className="flex max-w-xs flex-col items-end gap-2 text-right" role="status">
        <p className="flex items-start gap-1.5 text-xs text-destructive">
          <OctagonAlert aria-hidden className="mt-0.5 size-3.5 shrink-0" />
          {reconnect.status === "unreachable"
            ? "Session Insights is still not reachable after 5 minutes. Check the tray icon, then try again."
            : `Session Insights is back on ${reconnect.version}, so the update did not complete.`}
        </p>
        <Button size="sm" variant="outline" onClick={onTryAgain}>
          Try again
        </Button>
      </div>
    );
  }
  return (
    <p className="max-w-xs text-right text-xs" role="status">
      Waiting for Session Insights to restart. This can take a few minutes.
    </p>
  );
};
