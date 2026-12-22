import type { TrendsData, TrendSource, TrendWeek } from "./api";

/** Made-up answers of `GET /api/v1/trends` for the tests of this feature. */

export const PROJECT_ID = "a".repeat(64);

export const week = (overrides: Partial<TrendWeek> = {}): TrendWeek => ({
  week: "2026-W49",
  complete: true,
  sessions: 14,
  inputTokens: 12_000,
  outputTokens: 3_000,
  cacheReadTokens: 40_000,
  cacheWriteTokens: 5_000,
  reasoningTokens: null,
  models: [{ model: "example-model", tokens: 60_000, sessions: 9 }],
  toolCalls: 200,
  toolFailures: 8,
  skillInvocations: 12,
  sessionsWithSkills: 6,
  subagentInvocations: 4,
  sessionsWithSubagents: 2,
  harnessSessions: 11,
  ...overrides,
});

/** A week without stored rows: every figure null, as the API answers it. */
export const gap = (id: string, complete = true): TrendWeek => ({
  week: id,
  complete,
  sessions: null,
  inputTokens: null,
  outputTokens: null,
  cacheReadTokens: null,
  cacheWriteTokens: null,
  reasoningTokens: null,
  models: [],
  toolCalls: null,
  toolFailures: null,
  skillInvocations: null,
  sessionsWithSkills: null,
  subagentInvocations: null,
  sessionsWithSubagents: null,
  harnessSessions: null,
});

export const source = (weeks: TrendWeek[], overrides: Partial<TrendSource> = {}): TrendSource => ({
  source: "claude",
  historyFrom: "2026-11-30",
  otherProjectKeys: [],
  weeks,
  ...overrides,
});

export const answer = (overrides: Partial<TrendsData> = {}): TrendsData => ({
  usageHistory: "given",
  clearPending: false,
  storeUnreadable: false,
  projects: [
    { id: PROJECT_ID, name: "checkout-service", from: "2026-11-30", sessions: [{ source: "claude", sessions: 12 }] },
  ],
  sessionsWithoutProjectName: [],
  sources: [source([week()]), source([week({ sessions: 3 })], { source: "copilot" })],
  ...overrides,
});
