import { useQuery } from "@tanstack/react-query";
import { z } from "zod";
import { consentState } from "@/features/trends/api";
import { apiClient } from "@/infrastructure/api";
import type { ConsentText, OwnSessions } from "./components/ConsentTextView";

/**
 * `/api/v1/usage-history` (docs/api-contract.md). The schemas add no default: a missing field is an error, never a silent
 * 0. A field this client does not know is dropped.
 */
const textVersionsSchema = z.object({ current: z.number(), given: z.number().nullable() });

const actionSchema = z.object({ available: z.boolean(), reason: z.string().nullable() });

const usageHistorySchema = z.object({
  usageHistory: consentState,
  agentNames: consentState,
  usageHistoryText: textVersionsSchema,
  agentNamesText: textVersionsSchema,
  clearPending: z.boolean(),
  storeUnreadable: z.boolean(),
  excludedSessionsUnreadable: z.boolean(),
  heldSessions: z.number().optional(),
  projectKey: z.enum(["present", "missing", "unreadable"]),
  summary: z
    .object({
      months: z.number().nullable(),
      earliestDay: z.string().nullable(),
      rows: z.number().nullable(),
      bytes: z.number(),
      namesHeld: z.boolean(),
      nameRows: z.number().nullable(),
    })
    .nullable(),
  asideConsentFiles: z.array(z.object({ name: z.string(), bytes: z.number() })).nullable(),
  dataFolder: z.string(),
  folderFlags: z.object({
    dataRootConfigured: z.boolean(),
    dataRootSynchronised: z.boolean(),
    dataRootNetwork: z.boolean(),
    sourceOrConfigFolderConfigured: z.boolean(),
    processUserDiffersFromSourceOwner: z.boolean(),
    needsOwnSessionsConfirmation: z.boolean(),
  }),
  actions: z.object({ clear: actionSchema, newProjectKey: actionSchema }),
});

const textSchema: z.ZodType<ConsentText> = z.object({
  title: z.string(),
  versionLabel: z.string(),
  parts: z.array(z.object({ label: z.string().nullable(), text: z.string(), strong: z.boolean() })),
  moreInformation: z.array(z.object({ heading: z.string(), text: z.string() })),
});

const blockSchema: z.ZodType<OwnSessions["block"]> = z.object({
  heading: z.string(),
  warning: z.string(),
  confirmation: z.string(),
  consequence: z.string(),
  record: z.string(),
});

const raisedSchema: z.ZodType<OwnSessions["raised"][number]> = z.object({
  source: z.string(),
  kind: z.string(),
  reason: z.string(),
});

/** `version`, `revision`, `variant` and `form` name the text in `text`: a give or decline sends them back. */
const consentKindSchema = z.object({
  state: consentState,
  asks: z.boolean(),
  version: z.number(),
  revision: z.number(),
  variant: z.string(),
  form: z.string(),
  text: textSchema,
});

const consentSchema = z.object({
  usageHistory: consentKindSchema,
  agentNames: consentKindSchema,
  ownSessions: z.object({
    flagRaised: z.boolean(),
    confirmable: z.boolean(),
    paused: z.boolean(),
    raised: z.array(raisedSchema),
    block: blockSchema.nullable(),
    banner: z.object({ title: z.string(), context: z.string() }).nullable(),
    notices: z.array(z.object({ id: z.string(), text: z.string() })),
  }),
});

/** A count that is not known is `null`, never 0. */
const answerSchema = z.object({
  deleted: z
    .object({
      months: z.number().nullable(),
      rows: z.number().nullable(),
      bytes: z.number().nullable(),
      nameRows: z.number().nullable(),
    })
    .nullable(),
});

const clearSchema = z.object({ result: z.enum(["done", "done-without-access-rule", "nothing-to-clear"]) });

const projectKeySchema = z.object({ result: z.literal("created") });

export type UsageHistory = z.infer<typeof usageHistorySchema>;
export type UsageHistoryConsent = z.infer<typeof consentSchema>;
export type ClearResult = z.infer<typeof clearSchema>["result"];

/** The body of the consent PUT. A withdrawal names no text. */
export type ConsentAnswer = { kind: "usage-history" | "agent-names"; surface: "prompt" | "settings" } & (
  | { action: "withdraw" }
  | {
      action: "give" | "decline";
      textVersion: number;
      textRevision: number;
      textVariant: string;
      textForm: string;
      ownSessions?: { source: string; kind: string }[];
    }
);

/** The export is built from every stored file, so it may take far longer than an ordinary call. */
const EXPORT_TIMEOUT_MS = 5 * 60_000;

export const usageHistoryApi = {
  async get(signal?: AbortSignal): Promise<UsageHistory> {
    const { data } = await apiClient.get<unknown>("/usage-history", { signal });
    return usageHistorySchema.parse(data);
  },
  async clear(): Promise<ClearResult> {
    const { data } = await apiClient.delete<unknown>("/usage-history");
    return clearSchema.parse(data).result;
  },
  async consent(signal?: AbortSignal): Promise<UsageHistoryConsent> {
    const { data } = await apiClient.get<unknown>("/usage-history/consent", { signal });
    return consentSchema.parse(data);
  },
  async answerConsent(answer: ConsentAnswer): Promise<z.infer<typeof answerSchema>> {
    const { data } = await apiClient.put<unknown>("/usage-history/consent", answer);
    return answerSchema.parse(data);
  },
  async exportCopy(signal?: AbortSignal): Promise<Blob> {
    const { data } = await apiClient.get<Blob>("/usage-history/export", {
      responseType: "blob",
      timeout: EXPORT_TIMEOUT_MS,
      signal,
    });
    return data;
  },
  async startNewProjectKey(): Promise<void> {
    const { data } = await apiClient.post<unknown>("/usage-history/project-key");
    projectKeySchema.parse(data);
  },
};

export const usageHistoryKey = ["usage-history"] as const;

/**
 * Not below `usageHistoryKey`: a reset of that key would put this query back to loading, which hides an open consent
 * question (#555).
 */
export const consentKey = ["usage-history-consent"] as const;

/** Set once an answer is given in Settings: the prompt then asks nothing more in this load (#555). */
export const answeredInSettingsKey = ["usage-history-answered-in-settings"] as const;

/** The answer holds a local path (`dataFolder`), so it is not kept once no screen shows it. */
export const useUsageHistory = () =>
  useQuery({
    queryKey: usageHistoryKey,
    queryFn: ({ signal }) => usageHistoryApi.get(signal),
    gcTime: 0,
    staleTime: 0,
  });

/**
 * The consent questions and their texts. Fresh for five seconds, so that two screens that mount one after the other ask
 * once, and asked again on window focus after that. No data means: ask nothing.
 */
export const useUsageHistoryConsent = () =>
  useQuery({
    queryKey: consentKey,
    queryFn: ({ signal }) => usageHistoryApi.consent(signal),
    staleTime: 5_000,
    refetchOnWindowFocus: true,
  });
