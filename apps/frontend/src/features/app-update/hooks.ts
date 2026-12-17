import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useEffect, useState } from "react";
import { appUpdateApi, appUpdateSchemas } from "./api";

export const appUpdateKey = ["app", "update"] as const;

/** How often the dashboard asks the server for the update state: at most once a minute (criterion 6). */
export const APP_UPDATE_POLL_MS = 60_000;
export const RECONNECT_POLL_MS = 5_000;
export const RECONNECT_TIMEOUT_MS = 300_000;

/**
 * The server's last update result. It is shared by the Home banner and the Version row, polled once a minute, and not
 * refetched when the window regains focus or the network reconnects; `staleTime` keeps a page change from asking again.
 */
export const useAppUpdate = () =>
  useQuery({
    queryKey: appUpdateKey,
    queryFn: ({ signal }) => appUpdateApi.get(signal),
    refetchInterval: APP_UPDATE_POLL_MS,
    refetchOnWindowFocus: false,
    refetchOnReconnect: false,
    staleTime: APP_UPDATE_POLL_MS,
  });

export const useCheckAppUpdate = () => {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: () => appUpdateApi.check(),
    onSuccess: (result) => {
      // The state schema drops `fresh`, which belongs to the check alone.
      queryClient.setQueryData(appUpdateKey, appUpdateSchemas.state.parse(result));
    },
  });
};

export const useStartAppUpdate = () => useMutation({ mutationFn: (tag: string) => appUpdateApi.start(tag) });

export type Reconnect =
  | { status: "waiting" }
  | { status: "updated"; version: string }
  /** No answer from the server at the end of the wait. */
  | { status: "unreachable" }
  /** The server answered at the end of the wait, with the version it had before. */
  | { status: "same-version"; version: string };

/**
 * After the server accepted an update, asks /version every 5 s for up to 5 minutes. A version other than `oldVersion`
 * is success. At the end of the wait the two failures are told apart by the last answer: none, or the old version.
 */
export const useUpdateReconnect = (active: boolean, oldVersion: string | null): Reconnect => {
  const [timedOut, setTimedOut] = useState(false);
  const poll = useQuery({
    queryKey: ["app", "version"],
    queryFn: ({ signal }) => appUpdateApi.version(signal),
    enabled: active,
    refetchInterval: RECONNECT_POLL_MS,
    refetchOnWindowFocus: false,
    retry: false,
    gcTime: 0,
    staleTime: 0,
  });

  useEffect(() => {
    if (!active) return;
    const timer = setTimeout(() => setTimedOut(true), RECONNECT_TIMEOUT_MS);
    return () => {
      clearTimeout(timer);
      // Leaving the wait (Try again) starts the next one from zero.
      setTimedOut(false);
    };
  }, [active]);

  if (!active) return { status: "waiting" };
  if (poll.data !== undefined && oldVersion !== null && poll.data !== oldVersion)
    return { status: "updated", version: poll.data };
  if (!timedOut) return { status: "waiting" };
  return poll.isError || poll.data === undefined
    ? { status: "unreachable" }
    : { status: "same-version", version: poll.data };
};
