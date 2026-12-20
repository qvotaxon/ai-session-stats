/**
 * The cards of the Working style page: one entry per metric that may be shown, and the one that is held. The entries
 * follow docs/metrics.md and ADR-0029; registry tests read that file and fail when an entry drifts from it.
 *
 * There is no entry for user reply time, the blocked-time duration, Parallel tasks per hour or the repository
 * friction label: the page does not show them.
 */

export type SourceId = "claude" | "copilot";

/** The Privacy source of docs/metrics.md, as written there (the app's `DataSource` is mapped from it later). */
export type MetricsMdPrivacySource = "transcripts" | "your ratings" | "classification by your own CLI";

export type MetricKind = "series" | "categoryRows" | "share";

export type MetricEntry = {
  id: string;
  /** The card title: the `docs/metrics.md` heading in sentence case, or the part of the metric the card shows. */
  title: string;
  /** The `docs/metrics.md` heading of the metric. */
  heading: string;
  /** The unit as the card shows it. */
  unit: string;
  /** The minimum sample of a week, and what it counts. */
  minimum: number;
  sampleUnit: string;
  /** One whole item of the Unit line of that section, and the text of its Minimum line the card follows. */
  metricsMdUnit: string;
  metricsMdMinimum: string;
  /** The part of a two-part metric the card shows, or `null`. */
  part: "count" | "b" | null;
  kind: MetricKind;
  /** Whether the last complete week is compared with the median of the earlier weeks. */
  comparison: boolean;
  /** Whether the card has the "This week so far" line. */
  showInProgress: boolean;
  /** Whether the dimension set of the metric holds the task type. */
  taskTypeDimension: boolean;
  /** Why a set task-type filter cannot apply, for a metric without that dimension. */
  withoutTaskType: "permissionSetup" | "severalSessions" | null;
  /** The sources the card is shown for. Empty: the metric is held on both CLIs. */
  sources: readonly SourceId[];
  privacySource: { shown: MetricsMdPrivacySource; line: string };
};

const BOTH: readonly SourceId[] = ["claude", "copilot"];
const TRANSCRIPTS = { shown: "transcripts", line: "`transcripts`." } as const;
const PROMPTS_20 = "20 prompts with a value, per source and week";
const SESSIONS_5 = "5 sessions with an edit, per source and week";

/** Defaults of a card that compares and shows the week in progress. */
const series = {
  kind: "series",
  comparison: true,
  showInProgress: true,
  taskTypeDimension: true,
  withoutTaskType: null,
  part: null,
  sources: BOTH,
} as const;

export const METRICS: readonly MetricEntry[] = [
  {
    ...series,
    id: "context-size",
    title: "Context size per prompt",
    heading: "Context size per prompt",
    unit: "tokens",
    minimum: 20,
    sampleUnit: "prompts",
    metricsMdUnit: "tokens",
    metricsMdMinimum: PROMPTS_20,
    privacySource: TRANSCRIPTS,
  },
  {
    // Held on both CLIs: the figure can include the time at permission prompts. Unholding it is a change of
    // `sources` (and its info dialog and API), nothing else.
    ...series,
    id: "agent-working-time",
    title: "Agent working time per prompt",
    heading: "Agent working time per prompt",
    unit: "seconds",
    minimum: 20,
    sampleUnit: "prompts",
    metricsMdUnit: "seconds",
    metricsMdMinimum: PROMPTS_20,
    sources: [],
    privacySource: TRANSCRIPTS,
  },
  {
    ...series,
    id: "permission-waits",
    title: "Permission waits per 10 prompts",
    heading: "Blocked time per prompt",
    unit: "permission waits per 10 prompts",
    minimum: 30,
    sampleUnit: "prompts",
    metricsMdUnit: "permission waits (a count per prompt; per 10 prompts from the session up)",
    metricsMdMinimum: "for the count, 30 prompts in sessions that write permission events",
    part: "count",
    comparison: false,
    taskTypeDimension: false,
    withoutTaskType: "permissionSetup",
    privacySource: TRANSCRIPTS,
  },
  {
    ...series,
    id: "corrections",
    title: "Corrections per 10 prompts",
    heading: "Corrections per 10 prompts",
    unit: "corrections per 10 prompts",
    minimum: 30,
    sampleUnit: "labelled prompts",
    metricsMdUnit: "corrections per 10 prompts",
    metricsMdMinimum: "30 labelled prompts, per source and week",
    privacySource: {
      shown: "classification by your own CLI",
      line: "`classification by your own CLI` (a new source; see the scope rules).",
    },
  },
  {
    ...series,
    id: "clarifying-questions",
    title: "Clarifying questions at the start",
    heading: "Clarifying questions at the start",
    unit: "questions",
    minimum: 5,
    sampleUnit: "sessions with an edit",
    metricsMdUnit: "questions",
    metricsMdMinimum: SESSIONS_5,
    // The card shows the question-tool count only, so its source is the transcripts.
    privacySource: {
      shown: "transcripts",
      line: "`transcripts` (the plain-text part: `classification by your own CLI`).",
    },
  },
  {
    ...series,
    id: "searches-before-edit",
    title: "Searches before the first edit",
    heading: "Searches before the first edit",
    unit: "tool calls",
    minimum: 5,
    sampleUnit: "sessions with an edit",
    metricsMdUnit: "tool calls",
    metricsMdMinimum: SESSIONS_5,
    privacySource: TRANSCRIPTS,
  },
  {
    ...series,
    id: "build-test-failures",
    title: "Build and test failure rate",
    heading: "Build and test failure rate by command category",
    unit: "% of runs",
    minimum: 100,
    sampleUnit: "runs",
    metricsMdUnit: "% and counts",
    metricsMdMinimum: "100 runs per category, per source and week",
    kind: "categoryRows",
    comparison: false,
    showInProgress: false,
    privacySource: TRANSCRIPTS,
  },
  {
    ...series,
    id: "parallel-tasks",
    title: "Parallel tasks",
    heading: "Parallel tasks",
    unit: "other sessions",
    minimum: 5,
    sampleUnit: "sessions",
    metricsMdUnit: "other sessions (b)",
    metricsMdMinimum: "(b) 5 sessions",
    part: "b",
    taskTypeDimension: false,
    withoutTaskType: "severalSessions",
    privacySource: TRANSCRIPTS,
  },
  {
    ...series,
    id: "effort-rating-share",
    title: "Effort rating share",
    heading: "Effort rating share",
    unit: "rated sessions",
    minimum: 5,
    sampleUnit: "rated sessions",
    metricsMdUnit: "% of rated sessions",
    metricsMdMinimum: "5 rated sessions, per source and week",
    kind: "share",
    comparison: false,
    showInProgress: false,
    privacySource: {
      shown: "your ratings",
      line: "`your ratings` (a new source; see the scope rules).",
    },
  },
];

/** The entries a source shows. A held entry (no sources) is in none. */
export const metricsFor = (source: SourceId): MetricEntry[] => METRICS.filter((m) => m.sources.includes(source));

/** The held entries, for the fact line under the grid. */
export const heldMetrics = (): MetricEntry[] => METRICS.filter((m) => m.sources.length === 0);
