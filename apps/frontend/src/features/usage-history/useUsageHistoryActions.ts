import { useMutation, useQueryClient, type QueryClient } from "@tanstack/react-query";
import { trendsKey } from "@/features/trends/api";
import { toApiError } from "@/infrastructure/api";
import { usageHistoryExportErrorText } from "./codeTexts";
import { chooseExportTarget } from "./exportTarget";
import { answeredInSettingsKey, consentKey, usageHistoryApi, usageHistoryKey, type ConsentAnswer } from "./api";

/**
 * Call after every consent change, Clear and new project key. The trends are reset, not only marked stale: no withdrawn
 * or cleared figure may stay on screen. The two usage history queries keep their answer while they are asked again.
 */
export const refreshUsageHistory = (queryClient: QueryClient): void => {
  void queryClient.resetQueries({ queryKey: trendsKey });
  void queryClient.invalidateQueries({ queryKey: usageHistoryKey });
  void queryClient.invalidateQueries({ queryKey: consentKey });
};

/**
 * One answer to a consent question. It also refreshes after a failure: a refusal means the screen is out of date, and
 * after a withdrawal that did not finish the state is already `withdrawn`.
 */
export const useAnswerConsent = () => {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (answer: ConsentAnswer) => usageHistoryApi.answerConsent(answer),
    onMutate: (answer) => {
      if (answer.surface === "settings") queryClient.setQueryData(answeredInSettingsKey, true);
    },
    onSettled: () => refreshUsageHistory(queryClient),
  });
};

export const useStartNewProjectKey = () => {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: () => usageHistoryApi.startNewProjectKey(),
    onSettled: () => refreshUsageHistory(queryClient),
  });
};

/**
 * A copy of the stored history: first where it goes, then the fetch, so a cancel sends no request. A failure carries the
 * words for the screen.
 */
export const useExportUsageHistory = () =>
  useMutation({
    mutationFn: async (): Promise<"cancelled" | "saved" | "downloaded"> => {
      let chosen = false;
      try {
        const target = await chooseExportTarget();
        if (!target) return "cancelled";
        chosen = target.chosen;
        await target.save(await usageHistoryApi.exportCopy());
        return chosen ? "saved" : "downloaded";
      } catch (error) {
        throw new Error(usageHistoryExportErrorText(toApiError(error), chosen), { cause: error });
      }
    },
  });
