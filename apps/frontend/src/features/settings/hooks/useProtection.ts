import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { showToast } from "@/common/toast";
import { toastApiError } from "@/common/toastApiError";
import { protectionApi } from "../api/protectionApi";

export const protectionKey = ["claude", "protection"] as const;

export const useProtection = () =>
  useQuery({ queryKey: protectionKey, queryFn: ({ signal }) => protectionApi.get(signal) });

export const useEnableProtection = () => {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: () => protectionApi.enable(),
    onSuccess: (protection) => {
      queryClient.setQueryData(protectionKey, protection);
      showToast("success", "Deny rules added to Claude Code's settings.");
    },
    onError: (error) => toastApiError(error, "Could not add the deny rules"),
  });
};

export const useDisableProtection = () => {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: () => protectionApi.disable(),
    onSuccess: (protection) => {
      queryClient.setQueryData(protectionKey, protection);
      showToast("success", "Deny rules removed from Claude Code's settings.");
    },
    onError: (error) => toastApiError(error, "Could not remove the deny rules"),
  });
};
