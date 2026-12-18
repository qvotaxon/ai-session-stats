import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { showToast } from "@/common/toast";
import { toastApiError } from "@/common/toastApiError";
import { settingsApi } from "../api/settingsApi";

export const settingsKey = ["settings"] as const;

/** `refetchIntervalMs` keeps a page that shows the Windows state current while the tray reports it. */
export const useSettings = (refetchIntervalMs?: number) =>
  useQuery({
    queryKey: settingsKey,
    queryFn: ({ signal }) => settingsApi.get(signal),
    refetchInterval: refetchIntervalMs,
  });

export const useSetTerminal = () => {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (terminal: string) => settingsApi.setTerminal(terminal),
    onSuccess: (settings) => {
      queryClient.setQueryData(settingsKey, settings);
      const label = settings.terminals.find((option) => option.id === settings.terminal)?.label ?? settings.terminal;
      showToast("success", `Terminal set to ${label}.`);
    },
    onError: (error) => toastApiError(error, "Could not save the terminal choice"),
  });
};

/** A failure is shown in the card by the caller (`error`), not as a toast: the user has to act on it. */
export const useSetNotificationsEnabled = () => {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (enabled: boolean) => settingsApi.setNotificationsEnabled(enabled),
    onSuccess: (settings) => {
      queryClient.setQueryData(settingsKey, settings);
      showToast("success", `Windows notifications turned ${settings.notifications.enabled ? "on" : "off"}.`);
    },
  });
};
