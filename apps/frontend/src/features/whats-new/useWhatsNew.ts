import { useQuery } from "@tanstack/react-query";
import { useCallback, useEffect, useRef, useState } from "react";
import { useUpdateRestartWaiting } from "@/common/updateRestart/updateRestartContext";
import { appUpdateApi } from "@/features/app-update/api";
import { isPlainVersion, readLastSeen, writeLastSeen } from "./lastSeen";
import { loadChangelog } from "./loadChangelog";
import type { Summary } from "./parseChangelog";

const CHANGELOG_PATH = /^\/changelog\/?$/;

/** A summary to show, with the stored version it was prepared against (to notice another tab writing meanwhile). */
interface Prepared {
  summary: Summary;
  seen: string;
}

/**
 * Decides what to show for the installed version. Returns the summary to show, or null for nothing. It writes the
 * version itself only where nothing is shown (a fresh install, nothing to tell); a summary that is shown is written by
 * the dialog when it opens. Any failure means nothing is shown and nothing is written.
 */
const decide = async (version: string): Promise<Prepared | null> => {
  // A preview build reports x.y.z-preview: nothing to compare, nothing written.
  if (!isPlainVersion(version)) return null;
  const seen = readLastSeen();
  if (seen === "unavailable" || seen === version) return null;
  try {
    const { releases, summarise } = await loadChangelog();
    // Only the newest changelog entry is trusted: a source build (SDK default 1.0.0) or an old bundle matches nothing.
    if (releases[0]?.version !== version) return null;
    if (seen === null) {
      writeLastSeen(version);
      return null;
    }
    const summary = summarise(releases, version, seen);
    if (summary.kind === "none") {
      writeLastSeen(version);
      return null;
    }
    return { summary, seen };
  } catch (error) {
    if (import.meta.env.DEV) console.error("What's new: could not prepare the summary", error);
    return null;
  }
};

export interface WhatsNew {
  /** What to show, or null. Always null on the Changelog page, which already lists everything. */
  summary: Summary | null;
  /** The installed version the summary is for. */
  version: string | null;
  /**
   * Records the version as seen, as the dialog opens. False when it must not open: it could not be stored, or another
   * tab recorded a version while the changelog loaded (then the summary is not wanted here and nothing is written).
   */
  markShown: () => boolean;
  /** Forgets the pending summary without writing, for when another tab has shown it. */
  drop: () => void;
}

/**
 * Once per page load, compares the installed version (from /version) with the last version whose what's-new was shown.
 * `pathname` is the page in view. Nothing is decided while the user's own update restart is in progress.
 */
export const useWhatsNew = (pathname: string): WhatsNew => {
  const restarting = useUpdateRestartWaiting();
  const installed = useQuery({
    queryKey: ["whats-new", "installed-version"],
    queryFn: ({ signal }) => appUpdateApi.version(signal),
    enabled: !restarting,
    staleTime: Infinity,
    gcTime: Infinity,
    retry: false,
    refetchOnWindowFocus: false,
    refetchOnReconnect: false,
    refetchInterval: false,
  });
  const version = installed.data;
  const [pending, setPending] = useState<{ version: string; summary: Summary; seen: string } | null>(null);
  const decided = useRef(false);

  useEffect(() => {
    if (restarting || version === undefined || decided.current) return;
    decided.current = true;
    void decide(version).then((prepared) => setPending(prepared ? { version, ...prepared } : null));
  }, [restarting, version]);

  const onChangelog = CHANGELOG_PATH.test(pathname);
  // The user is already reading the full list: do not open over it, and not later either (adjusted during render, so
  // the summary is never offered for even one render).
  const [skipped, setSkipped] = useState(false);
  if (pending && onChangelog && !skipped) setSkipped(true);
  useEffect(() => {
    if (pending && onChangelog) writeLastSeen(pending.version);
  }, [pending, onChangelog]);

  const markShown = useCallback(() => {
    if (!pending) return false;
    // Read again: another tab may have recorded a version while the changelog was loading, before the storage
    // listener existed. Then this tab shows nothing and writes nothing.
    if (readLastSeen() !== pending.seen) return false;
    return writeLastSeen(pending.version);
  }, [pending]);
  const drop = useCallback(() => setPending(null), []);

  return {
    summary: onChangelog || skipped ? null : (pending?.summary ?? null),
    version: pending?.version ?? null,
    markShown,
    drop,
  };
};
