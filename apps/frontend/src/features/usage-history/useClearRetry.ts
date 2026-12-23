import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { trendsKey } from "@/features/trends/api";
import { toApiError, type ApiError } from "@/infrastructure/api";
import { usageHistoryApi, usageHistoryKey, type ClearResult } from "./api";

/** The last answer of "Try again", and the call itself. */
export type ClearRetryState = { busy: boolean; result?: ClearResult; error?: ApiError; retry: () => void };

/**
 * "Try again" for a Clear that did not finish. Call it in the host, above the states that replace each other: the reset
 * after an answer takes the notice off the screen for a moment, and the answer has to outlive that.
 */
export const useClearRetry = (): ClearRetryState => {
  const queryClient = useQueryClient();
  const [last, setLast] = useState<{ result?: ClearResult; error?: ApiError }>({});

  // After every answer of the server, what the screens show is out of date. Without an answer nothing changed.
  const reset = () => {
    void queryClient.resetQueries({ queryKey: trendsKey });
    void queryClient.resetQueries({ queryKey: usageHistoryKey });
  };

  const { mutate, isPending } = useMutation({
    mutationFn: () => usageHistoryApi.clear(),
    onSuccess: (result) => {
      setLast({ result });
      reset();
    },
    onError: (cause) => {
      const error = toApiError(cause);
      setLast({ error });
      if (!error.unreachable) reset();
    },
  });

  return { busy: isPending, ...last, retry: () => mutate() };
};
