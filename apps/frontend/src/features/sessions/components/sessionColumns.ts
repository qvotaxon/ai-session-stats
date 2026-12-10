/** Column ids of the sessions table, in table order. */
export const CLOSED_COLUMNS = [
  "source",
  "title",
  "project",
  "lastActivityAt",
  "startedAt",
  "durationSeconds",
  "models",
  "totalTokens",
  "toolCallCount",
  "hookCount",
  "guardCount",
  "subagentCount",
  "latestReportStatus",
] as const;

/** The columns that stay while the detail panel is open; the panel repeats the rest. */
export const PANEL_COLUMNS: readonly string[] = ["source", "title", "lastActivityAt", "totalTokens"];

/** Width of each column in px. The title column takes what is left, and never less than `TITLE_MIN_WIDTH`. */
export const COLUMN_WIDTH: Record<string, number> = {
  source: 96,
  project: 120,
  lastActivityAt: 120,
  startedAt: 120,
  durationSeconds: 88,
  models: 120,
  totalTokens: 80,
  toolCallCount: 64,
  hookCount: 64,
  guardCount: 64,
  subagentCount: 92,
  latestReportStatus: 128,
};
export const TITLE_MIN_WIDTH = 200;

/** From the most to the least important: the list drops columns from the end as it narrows. */
const PRIORITY: readonly string[] = [
  "source",
  "title",
  "lastActivityAt",
  "totalTokens",
  "durationSeconds",
  "project",
  "toolCallCount",
  "models",
  "startedAt",
  "hookCount",
  "guardCount",
  "subagentCount",
  "latestReportStatus",
];
const ALWAYS = 4;

/**
 * The columns to show in a list `width` px wide, so the table never scrolls sideways: Source, Title, Last active and
 * Tokens always, the rest in priority order while they fit (Report goes first, then Subagents), and only the panel
 * columns while the detail panel is open.
 */
export const visibleColumnIds = (width: number, panelOpen: boolean): readonly string[] => {
  if (panelOpen) return PANEL_COLUMNS;
  const keep = new Set(PRIORITY.slice(0, ALWAYS));
  let used = TITLE_MIN_WIDTH + PRIORITY.slice(0, ALWAYS).reduce((sum, id) => sum + (COLUMN_WIDTH[id] ?? 0), 0);
  for (const id of PRIORITY.slice(ALWAYS)) {
    const next = used + (COLUMN_WIDTH[id] ?? 0);
    if (next > width) break;
    used = next;
    keep.add(id);
  }
  return CLOSED_COLUMNS.filter((id) => keep.has(id));
};
