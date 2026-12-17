import { createContext, useContext, useEffect } from "react";

interface UpdateRestartValue {
  /** True while the user has confirmed an update on this page and the wait for the restarted server is running. */
  waiting: boolean;
  setWaiting: (waiting: boolean) => void;
}

export const UpdateRestartContext = createContext<UpdateRestartValue>({ waiting: false, setWaiting: () => undefined });

/** Whether the server is expected to be down because of an update the user confirmed here. */
export const useUpdateRestartWaiting = (): boolean => useContext(UpdateRestartContext).waiting;

/**
 * The Version row calls this with whether its recorded reconnect wait is running. It ends with the wait, and when the
 * row leaves the page, so no other page and no reload ever shows the calm state.
 */
export const useAnnounceUpdateRestart = (waiting: boolean): void => {
  const { setWaiting } = useContext(UpdateRestartContext);
  useEffect(() => {
    if (!waiting) return;
    setWaiting(true);
    return () => setWaiting(false);
  }, [waiting, setWaiting]);
};
