/**
 * Shared types and the privacy sentence of the info dialog (docs/design-system/components.md, "Info dialog").
 * A plain `.ts` file next to `info-dialog.tsx`, so the component file exports only a component
 * (`react-refresh/only-export-components`), as count-list does with `count-list-summary.ts`.
 */

/** Where a figure comes from. A figure from another source adds its source and its own true sentence here. */
export type DataSource = "transcripts" | "usage-history" | "claude-status-line";

export const PRIVACY_TEXT: Record<DataSource, string> = {
  transcripts:
    "Session Insights calculates these figures on this machine, from your own transcripts only. Session Insights does not send them anywhere.",
  "usage-history":
    "Session Insights calculates these figures on this computer, from the usage history it keeps about your own sessions. Session Insights does not send them anywhere.",
  "claude-status-line":
    "Session Insights calculates these figures on this computer, from the usage limits that Claude Code reports through its status line. Session Insights does not send them anywhere.",
};

export type MetricInfo = {
  title: string;
  lead: string;
  source: DataSource;
  useItTo: string[];
  callout?: string;
  terms: { term: string; meaning: string }[];
  aboutTheData: string[];
  readingTheFigures: string[];
  howItIsCalculated: string[];
  formula?: string;
};
