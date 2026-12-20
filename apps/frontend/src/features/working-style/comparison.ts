/**
 * The comparison rules of the Working style page, as pure functions (docs/metrics.md, "Comparisons" and "Working
 * style"; ADR-0029). The last complete ISO week is compared with the median of at least 4 earlier weeks with data in
 * the range. The result is a signed difference with its basis and sample. No type here has a field for a tone, a
 * colour, a score or a target, and the week in progress is never compared.
 */

import { METRICS } from "./metrics";

/** The earlier weeks with data a comparison needs. */
export const MIN_EARLIER_WEEKS = 4;

/** Complete weeks of the range, or every complete week. */
export type Range = 8 | 13 | 26 | "all";

export type WeekPoint = {
  /** ISO week id, such as `2026-W50`. Ids sort in time order as text. */
  weekId: string;
  complete: boolean;
  /** `null` whenever `meetsMinimum` is false: the API sends no value below a minimum. */
  value: number | null;
  sample: number;
  meetsMinimum: boolean;
};

export type SeriesInput = {
  /** Every complete week of the range, from the API; `buildSeriesState` assumes none is missing. */
  weeks: WeekPoint[];
  range: Range;
  unit: string;
  minimum: number;
  sampleUnit: string;
  /** Whether the card compares the last complete week at all. */
  comparison: boolean;
  /** Whether the card shows "This week so far". */
  showInProgress: boolean;
};

export type TooLittleData = { have: number; need: number; sampleUnit: string };

/** The one text for "N of M". The compared week, the rows, the week in progress and the single-week cards use it. */
export const formatTooLittleData = ({ have, need, sampleUnit }: TooLittleData): string =>
  `too little data, ${have} of ${need} ${sampleUnit}`;

export type Compared =
  | { kind: "notAvailable"; reason: "noCompleteWeek" }
  | ({ kind: "tooLittleData"; weekId: string } & TooLittleData)
  | {
      kind: "value";
      weekId: string;
      value: number;
      unit: string;
      sample: number;
      /** Set when the card compares and the week meets its minimum, but too few earlier weeks have data. */
      noComparison?: { have: number; need: number };
    }
  | {
      kind: "comparison";
      weekId: string;
      value: number;
      unit: string;
      sample: number;
      median: number;
      difference: number;
      arrow: "up" | "down" | "flat";
      basis: { earlierWeeks: number };
    };

export type ChartPoint = { weekId: string; value: number | null };

export type Row =
  | { weekId: string; kind: "value"; value: number; sample: number }
  | ({ weekId: string; kind: "tooLittleData" } & TooLittleData);

export type InProgress =
  | { kind: "value"; weekId: string; value: number; unit: string; sample: number }
  | ({ kind: "tooLittleData"; weekId: string } & TooLittleData);

export type SeriesState = {
  compared: Compared;
  /** Complete weeks of the range only. `median` is one flat number, set only when `compared` is a comparison. */
  chart: { points: ChartPoint[]; median: number | null };
  rows: Row[];
  inProgress: InProgress | null;
};

/** The median of at least one number; of an even count the mean of the two middle values. */
export const median = (values: number[]): number => {
  const sorted = [...values].sort((a, b) => a - b);
  const middle = Math.floor(sorted.length / 2);
  return sorted.length % 2 === 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
};

const byWeek = (a: WeekPoint, b: WeekPoint) => a.weekId.localeCompare(b.weekId);

const withData = (week: WeekPoint): week is WeekPoint & { value: number } => week.meetsMinimum && week.value !== null;

const belowMinimum = (
  week: WeekPoint,
  input: SeriesInput,
): { kind: "tooLittleData"; weekId: string } & TooLittleData => ({
  kind: "tooLittleData",
  weekId: week.weekId,
  have: week.sample,
  need: input.minimum,
  sampleUnit: input.sampleUnit,
});

const comparedState = (last: WeekPoint, earlier: WeekPoint[], input: SeriesInput): Compared => {
  if (!withData(last)) return belowMinimum(last, input);
  const week = { weekId: last.weekId, value: last.value, unit: input.unit, sample: last.sample };
  if (!input.comparison) return { kind: "value", ...week };

  const data = earlier.filter(withData).map((w) => w.value);
  if (data.length < MIN_EARLIER_WEEKS) {
    return { kind: "value", ...week, noComparison: { have: data.length, need: MIN_EARLIER_WEEKS } };
  }
  const base = median(data);
  const difference = last.value - base;
  return {
    kind: "comparison",
    ...week,
    median: base,
    difference,
    arrow: difference > 0 ? "up" : difference < 0 ? "down" : "flat",
    basis: { earlierWeeks: data.length },
  };
};

const inProgressState = (weeks: WeekPoint[], input: SeriesInput): InProgress | null => {
  if (!input.showInProgress) return null;
  const current = weeks
    .filter((w) => !w.complete)
    .sort(byWeek)
    .at(-1);
  if (!current || current.sample === 0) return null;
  if (withData(current)) {
    return { kind: "value", weekId: current.weekId, value: current.value, unit: input.unit, sample: current.sample };
  }
  return belowMinimum(current, input);
};

/** The state of a series card: the compared week, the chart, the screen-reader rows and the week in progress. */
export const buildSeriesState = (input: SeriesInput): SeriesState => {
  const complete = input.weeks.filter((w) => w.complete).sort(byWeek);
  const inProgress = inProgressState(input.weeks, input);
  if (complete.length === 0) {
    return {
      compared: { kind: "notAvailable", reason: "noCompleteWeek" },
      chart: { points: [], median: null },
      rows: [],
      inProgress,
    };
  }

  const inRange = input.range === "all" ? complete : complete.slice(-input.range);
  const last = inRange[inRange.length - 1];
  const compared = comparedState(last, inRange.slice(0, -1), input);

  return {
    compared,
    chart: {
      points: inRange.map((w) => ({ weekId: w.weekId, value: withData(w) ? w.value : null })),
      median: compared.kind === "comparison" ? compared.median : null,
    },
    rows: inRange.map((w): Row =>
      withData(w)
        ? { weekId: w.weekId, kind: "value", value: w.value, sample: w.sample }
        : { ...belowMinimum(w, input), kind: "tooLittleData" },
    ),
    inProgress,
  };
};

/** The registry holds each minimum once (and a test pins it to docs/metrics.md); these two read it from there. */
const minimumOf = (id: string): number => {
  const entry = METRICS.find((m) => m.id === id);
  if (!entry) throw new Error(`no registry entry ${id}`);
  return entry.minimum;
};
export const MIN_RATED_SESSIONS = minimumOf("effort-rating-share");
export const MIN_RUNS_FOR_RATE = minimumOf("build-test-failures");

export type Rating = "smooth" | "someFriction" | "hardGoing";
export const RATINGS: readonly Rating[] = ["smooth", "someFriction", "hardGoing"];

export type SingleWeekInput =
  | {
      kind: "share";
      /** The API withholds `sessions` and `counts` below 5 rated sessions. */
      week: {
        weekId: string;
        ratedSessions: number;
        sessions?: number;
        counts?: Record<Rating, number>;
      } | null;
    }
  | {
      kind: "categoryRows";
      week: { weekId: string; categories: { category: string; runs: number; failures: number }[] } | null;
    };

export type SingleWeekState =
  | { kind: "notAvailable"; reason: "noCompleteWeek" | "incomplete" }
  | ({ kind: "tooLittleData"; weekId: string } & TooLittleData)
  | {
      kind: "value";
      weekId: string;
      share: { ratedSessions: number; sessions: number; segments: { rating: Rating; count: number }[] };
    }
  | {
      kind: "value";
      weekId: string;
      categories: {
        top: { category: string; runs: number; failures: number; rate: number }[];
        below: { category: string; runs: number; failures: number }[];
      };
    };

/**
 * The state of the build and test card or the effort share card. They show the last complete week only, with no
 * comparison, no median and no week in progress.
 */
export const singleWeekState = (input: SingleWeekInput): SingleWeekState => {
  if (input.week === null) return { kind: "notAvailable", reason: "noCompleteWeek" };

  if (input.kind === "share") {
    const { weekId, ratedSessions, sessions, counts } = input.week;
    if (ratedSessions < MIN_RATED_SESSIONS) {
      return {
        kind: "tooLittleData",
        weekId,
        have: ratedSessions,
        need: MIN_RATED_SESSIONS,
        sampleUnit: "rated sessions",
      };
    }
    if (sessions === undefined || counts === undefined) return { kind: "notAvailable", reason: "incomplete" };
    return {
      kind: "value",
      weekId,
      share: { ratedSessions, sessions, segments: RATINGS.map((rating) => ({ rating, count: counts[rating] })) },
    };
  }

  const { weekId, categories } = input.week;
  const top = categories.filter((c) => c.runs >= MIN_RUNS_FOR_RATE).map((c) => ({ ...c, rate: c.failures / c.runs }));
  const below = categories.filter((c) => c.runs < MIN_RUNS_FOR_RATE);
  return { kind: "value", weekId, categories: { top, below } };
};
