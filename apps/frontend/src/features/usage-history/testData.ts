import type { UsageHistory, UsageHistoryConsent } from "./api";

/** Made-up answers of `/api/v1/usage-history` with every field of the contract (docs/api-contract.md). */
export const makeUsageHistory = (overrides: Partial<UsageHistory> = {}): UsageHistory => ({
  usageHistory: "given",
  agentNames: "not-asked",
  usageHistoryText: { current: 1, given: 1 },
  agentNamesText: { current: 1, given: null },
  clearPending: false,
  storeUnreadable: false,
  excludedSessionsUnreadable: false,
  heldSessions: 0,
  projectKey: "present",
  summary: { months: 3, earliestDay: "2026-10-05", rows: 1200, bytes: 345_678, namesHeld: true, nameRows: 40 },
  asideConsentFiles: [],
  dataFolder: "D:\\Example",
  folderFlags: {
    dataRootConfigured: false,
    dataRootSynchronised: false,
    dataRootNetwork: false,
    sourceOrConfigFolderConfigured: false,
    processUserDiffersFromSourceOwner: false,
    needsOwnSessionsConfirmation: false,
  },
  actions: {
    clear: { available: true, reason: null },
    newProjectKey: { available: false, reason: "project-key-present" },
  },
  ...overrides,
});

const kindView = (title: string): UsageHistoryConsent["usageHistory"] => ({
  state: "declined",
  asks: false,
  version: 1,
  revision: 1,
  variant: "default-folder",
  form: "normal",
  text: {
    title,
    versionLabel: "Version 1",
    parts: [{ label: null, text: "An example paragraph.", strong: false }],
    moreInformation: [{ heading: "Example heading", text: "An example section." }],
  },
});

/** A consent view in which nothing asks and nothing is paused. */
export const makeConsentView = (overrides: Partial<UsageHistoryConsent> = {}): UsageHistoryConsent => ({
  usageHistory: kindView("Keep your usage history"),
  agentNames: kindView("Keep the names of agents, skills and plugins"),
  ownSessions: {
    flagRaised: false,
    confirmable: true,
    paused: false,
    raised: [],
    block: null,
    banner: null,
    notices: [],
  },
  ...overrides,
});
