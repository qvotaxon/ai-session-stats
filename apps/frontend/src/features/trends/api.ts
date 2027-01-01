import { skipToken, useQuery, useQueryClient } from "@tanstack/react-query";
import { useCallback } from "react";
import { z } from "zod";
import { apiClient } from "@/infrastructure/api";

/**
 * `GET /api/v1/trends` (docs/api-contract.md). The schemas add no default: a missing field is an error, never a silent
 * 0. A field this page does not know is dropped.
 */

/** The state of one consent kind, as `/trends` and `/usage-history` send it. */
export const consentState = z.enum([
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
  hooks: figure,
  hookFailures: figure,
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
  /** Sent only after a withdrawal that is not saved: the stored data is not used until the app restarts. */
  stopped: z.boolean().optional(),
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
  async names(params: TrendsParams, signal?: AbortSignal): Promise<NamesData> {
    const { data } = await apiClient.get<unknown>("/trends/names", { params, signal });
    return namesSchema.parse(data);
  },
};

/** `GET /api/v1/trends/names`. `names: null` means the source does not record the kind; `[]` means none in the range. */
export const namesSchema = z.object({
  usageHistory: consentState,
  agentNames: consentState,
  clearPending: z.boolean(),
  storeUnreadable: z.boolean(),
  stopped: z.boolean().optional(),
  sources: z.array(
    z.object({
      source,
      sessions: z.number(),
      kinds: z.array(
        z.object({
          kind: z.enum(["skill", "subagent", "plugin"]),
          invocations: figure,
          names: z
            .array(z.object({ name: z.string().nullable(), invocations: z.number(), sessions: z.number() }))
            .nullable(),
        }),
      ),
    }),
  ),
});

export type NamesData = z.infer<typeof namesSchema>;
export type NameSource = NamesData["sources"][number];
export type NameKind = NameSource["kinds"][number];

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

/** Stored names, under the same rules as the figures: asked again every time, not cached after the view is left. */
export const useTrendNames = (params: TrendsParams) =>
  useQuery({
    queryKey: [...trendsKey, "names", params],
    queryFn: ({ signal }) => trendsApi.names(params, signal),
    gcTime: 0,
    staleTime: 0,
  });

type KeptLists = Pick<TrendsData, "projects" | "sessionsWithoutProjectName">;

const listsKey = [...trendsKey, "lists"] as const;

/**
 * The project lists of the last answer with figures, so that the filter bar can stay while another choice loads. They
 * hold folder names and session counts, so they are kept as a query under `trendsKey` and nowhere else: every
 * `resetQueries` empties them, also when the request after it fails.
 */
export const useKeptLists = () => {
  const queryClient = useQueryClient();
  const { data } = useQuery<KeptLists | null>({
    queryKey: listsKey,
    queryFn: skipToken,
    gcTime: 0,
    staleTime: Infinity,
  });
  const keep = useCallback((lists: KeptLists | null) => queryClient.setQueryData(listsKey, lists), [queryClient]);
  return [data ?? null, keep] as const;
};
