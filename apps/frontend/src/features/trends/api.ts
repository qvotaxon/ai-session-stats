import { useQuery } from "@tanstack/react-query";
import { z } from "zod";
import { apiClient } from "@/infrastructure/api";

/**
 * `GET /api/v1/trends` (docs/api-contract.md). The schemas add no default: a missing field is an error, never a silent
 * 0. A field this page does not know is dropped.
 */

const consentState = z.enum([
  "record-missing",
  "record-unreadable",
  "not-asked",
  "withdrawn",
  "given",
  "new-text-pending",
  "new-text-declined",
  "declined",
]);

const source = z.enum(["claude", "copilot"]);
const figure = z.number().nullable();
const sourceSessions = z.object({ source, sessions: z.number() });

const week = z.object({
  week: z.string(),
  complete: z.boolean(),
  sessions: figure,
  inputTokens: figure,
  outputTokens: figure,
  cacheReadTokens: figure,
  cacheWriteTokens: figure,
  reasoningTokens: figure,
  models: z.array(z.object({ model: z.string().nullable(), tokens: figure, sessions: z.number() })),
  toolCalls: figure,
  toolFailures: figure,
  skillInvocations: figure,
  sessionsWithSkills: figure,
  subagentInvocations: figure,
  sessionsWithSubagents: figure,
  harnessSessions: figure,
});

export const trendsSchema = z.object({
  usageHistory: consentState,
  clearPending: z.boolean(),
  storeUnreadable: z.boolean(),
  heldSessions: z.number().optional(),
  projects: z.array(
    z.object({ id: z.string(), name: z.string(), from: z.string(), sessions: z.array(sourceSessions) }),
  ),
  sessionsWithoutProjectName: z.array(sourceSessions),
  sources: z.array(
    z.object({
      source,
      historyFrom: z.string(),
      otherProjectKeys: z.array(z.object({ from: z.string(), to: z.string() })),
      weeks: z.array(week),
    }),
  ),
});

export type TrendsData = z.infer<typeof trendsSchema>;
export type TrendSource = TrendsData["sources"][number];
export type TrendWeek = TrendSource["weeks"][number];
export type SourceId = TrendSource["source"];

/** The page never sends `source` or `to` (plan section 7). */
export type TrendsParams = { from?: string; project?: string };

export const trendsApi = {
  async get(params: TrendsParams, signal?: AbortSignal): Promise<TrendsData> {
    const { data } = await apiClient.get<unknown>("/trends", { params, signal });
    return trendsSchema.parse(data);
  },
};

/** Holds every trends query. Clear, withdraw and each consent change call `resetQueries` on it, never `removeQueries`. */
export const trendsKey = ["trends"] as const;

/**
 * Withdrawn or cleared figures must not come back from the browser's memory: nothing is cached, and no placeholder or
 * previous data is kept while a filter changes.
 */
export const useTrends = (params: TrendsParams, refetchInterval: (data?: TrendsData) => number | false) =>
  useQuery({
    queryKey: [...trendsKey, "figures", params],
    queryFn: ({ signal }) => trendsApi.get(params, signal),
    gcTime: 0,
    staleTime: 0,
    refetchInterval: (query) => refetchInterval(query.state.data),
  });
