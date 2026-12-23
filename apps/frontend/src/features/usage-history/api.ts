import { useQuery } from "@tanstack/react-query";
import { z } from "zod";
import { apiClient } from "@/infrastructure/api";

/**
 * `/api/v1/usage-history` (docs/api-contract.md). Only the fields a screen reads so far are in the schema; a field this
 * client does not know is dropped.
 */
const usageHistorySchema = z.object({ clearPending: z.boolean(), dataFolder: z.string() });

const clearSchema = z.object({ result: z.enum(["done", "done-without-access-rule", "nothing-to-clear"]) });

export type UsageHistory = z.infer<typeof usageHistorySchema>;
export type ClearResult = z.infer<typeof clearSchema>["result"];

export const usageHistoryApi = {
  async get(signal?: AbortSignal): Promise<UsageHistory> {
    const { data } = await apiClient.get<unknown>("/usage-history", { signal });
    return usageHistorySchema.parse(data);
  },
  async clear(): Promise<ClearResult> {
    const { data } = await apiClient.delete<unknown>("/usage-history");
    return clearSchema.parse(data).result;
  },
};

export const usageHistoryKey = ["usage-history"] as const;

/** The answer holds a local path (`dataFolder`), so it is not kept once no screen shows it. */
export const useUsageHistory = () =>
  useQuery({
    queryKey: usageHistoryKey,
    queryFn: ({ signal }) => usageHistoryApi.get(signal),
    gcTime: 0,
    staleTime: 0,
  });
