import { failureRateText, hasEnoughSample } from "@/features/overview/metricThresholds";
import { formatNumber } from "@/features/working-style/format";
import { weekMonday } from "@/features/working-style/weeks";
import { formatPercent } from "@/lib/format";
import type { NameKind, NamesData, SourceId, TrendSource, TrendsData, TrendWeek } from "./api";
import type { ChartCardId } from "./trendInfo";

/** What the trend cards show, worked out from one answer of the API. No figure is compared, ranked or coloured. */

export const SOURCE_NAMES: Record<SourceId, string> = { claude: "Claude", copilot: "Copilot" };
export const SOURCES: readonly SourceId[] = ["claude", "copilot"];

const NOT_AVAILABLE = "not available";
/** In a table only, where the column does not apply to the row (docs/design-system/writing.md). */
const NO_SUCH_FIGURE = "—";
const MONTHS = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"] as const;

export type PageState =
  | "clearPending"
  | "off"
  | "noRecord"
  | "storeUnreadable"
  /** A withdrawal is not saved, so the stored history is not used. */
  | "stopped"
  /** Nothing stored yet, and the first pass can still bring figures: the page asks again. */
  | "waiting"
  | "empty"
  | "figures";

/** The first state that applies, from the top, decides what stands in place of the figures. */
export const pageState = (data: TrendsData): PageState => {
  const state = data.usageHistory;
  if (data.clearPending && state !== "withdrawn") return "clearPending";
  if (state === "not-asked" || state === "declined" || state === "withdrawn") return "off";
  if (state === "record-missing" || state === "record-unreadable") return "noRecord";
  if (data.stopped) return "stopped";
  if (data.storeUnreadable) return "storeUnreadable";
  // Both lists follow no date and no project filter, and every stored session is in one of them.
  if (data.projects.length === 0 && data.sessionsWithoutProjectName.length === 0) {
    return state === "given" && data.heldSessions === undefined ? "waiting" : "empty";
  }
  return "figures";
};

type Day = { year: number; month: number; day: number };

/** `yyyy-MM-dd` read as its three numbers: `new Date(text)` shifts a day west of UTC. */
export const parseDay = (text: string): Day => {
  const [year, month, day] = text.split("-").map(Number);
  return { year, month: month - 1, day };
};

export const formatDay = ({ year, month, day }: Day, withYear: boolean): string =>
  `${day} ${MONTHS[month]}${withYear ? ` ${year}` : ""}`;

/** Whether the weeks on screen start in more than one year; labels then show the year. */
export const crossesYear = (sources: readonly TrendSource[]): boolean =>
  new Set(sources.flatMap((source) => source.weeks.map((week) => weekMonday(week.week).year))).size > 1;

const utc = ({ year, month, day }: Day) => Date.UTC(year, month, day);

const underOtherKey = (source: TrendSource, week: TrendWeek): boolean => {
  const monday = utc(weekMonday(week.week));
  const sunday = monday + 6 * 86_400_000;
  return source.otherProjectKeys.some(
    (range) => utc(parseDay(range.from)) <= sunday && utc(parseDay(range.to)) >= monday,
  );
};

const weekLabel = (source: TrendSource, week: TrendWeek, withYear: boolean): string => {
  if (!week.complete) return "This week so far";
  const monday = weekMonday(week.week);
  const from = parseDay(source.historyFrom);
  const startsLater = utc(from) > utc(monday) && utc(from) <= utc(monday) + 6 * 86_400_000;
  const label = `Week of ${formatDay(monday, withYear)}`;
  return startsLater ? `${label}, from ${formatDay(from, withYear)}` : label;
};

const number = (value: number | null): string => (value === null ? NOT_AVAILABLE : formatNumber(value));

const share = (part: number | null, whole: number | null): string =>
  part === null || whole === null || whole === 0 ? NOT_AVAILABLE : formatPercent(part / whole);

export const ofSessions = (part: number | null, sessions: number | null): string =>
  part === null || sessions === null ? NOT_AVAILABLE : `${part} of ${sessions} sessions`;

// Models ----------------------------------------------------------------------------------------------------------------

const TOP_MODELS = 4;
const OTHER_MODELS = "Other models";

type Model = { model: string | null; total: number | null };

const sumOrNull = (values: readonly (number | null)[]): number | null => {
  const present = values.filter((value): value is number => value !== null);
  return present.length === 0 ? null : present.reduce((sum, value) => sum + value, 0);
};

export const modelName = (model: string | null): string => model ?? "Model not recorded";

/** Most tokens in the range first, ties A to Z with "Model not recorded" last; models without any token value last. */
export const rankModels = (weeks: readonly TrendWeek[]): Model[] => {
  const tokens = new Map<string | null, (number | null)[]>();
  for (const entry of weeks.flatMap((week) => week.models)) {
    tokens.set(entry.model, [...(tokens.get(entry.model) ?? []), entry.tokens]);
  }
  return [...tokens]
    .map(([model, values]) => ({ model, total: sumOrNull(values) }))
    .sort((a, b) => {
      if (a.total !== b.total) {
        if (a.total === null) return 1;
        if (b.total === null) return -1;
        return b.total - a.total;
      }
      if (a.model === null) return 1;
      if (b.model === null) return -1;
      return a.model.localeCompare(b.model, "en");
    });
};

/**
 * One model in one week. In a week with stored sessions a model that is not listed has 0 sessions, and 0 tokens when at
 * least one model of that week has a token value; without one, the tokens of every model are not available.
 */
export const modelInWeek = (
  week: TrendWeek,
  model: string | null,
): { tokens: number | null; sessions: number | null } => {
  if (week.sessions === null) return { tokens: null, sessions: null };
  const listed = week.models.find((entry) => entry.model === model);
  if (listed) return listed;
  return { tokens: week.models.some((entry) => entry.tokens !== null) ? 0 : null, sessions: 0 };
};

// Cards -----------------------------------------------------------------------------------------------------------------

export type ChartSeries = {
  key: string;
  label: string;
  /** "Other models" takes the last chart colour, wherever it stands. */
  other?: boolean;
};

export type ChartPoint = {
  weekId: string;
  /** The week's Monday, "7 Dec" or "7 Dec 2026". */
  label: string;
  /** A week without rows under another project key: the chart marks the break. */
  otherKey: boolean;
  values: Record<string, number | null>;
};

export type ChartModel = {
  id: string;
  unit: string;
  format: "number" | "percent";
  series: ChartSeries[];
  points: ChartPoint[];
  /** Said in place of the chart when it has no point. */
  emptyReason: string | null;
};

export type TableRowModel = {
  key: string;
  week: string;
  /** Instead of figures, for a week without stored rows. */
  note: string | null;
  cells: string[];
};

export type CardModel = {
  charts: ChartModel[];
  table: { columns: string[]; rows: TableRowModel[] };
};

type ChartSpec = {
  id: string;
  unit: string;
  format?: "percent";
  series: ChartSeries[];
  value: (week: TrendWeek, key: string) => number | null;
  emptyReason?: (complete: readonly TrendWeek[]) => string | null;
};

type CardSpec = {
  charts: ChartSpec[];
  columns: string[];
  /** The table rows of one week with stored sessions; most cards have one. */
  rows: (week: TrendWeek) => string[][];
};

const rateOf = (calls: number | null, failures: number | null): number | null =>
  calls !== null && failures !== null && hasEnoughSample(calls) ? failures / calls : null;

export const rateText = (calls: number | null, failures: number | null): string => {
  if (calls === null || failures === null || calls === 0) return NOT_AVAILABLE;
  return hasEnoughSample(calls) ? (failureRateText(failures, calls) ?? NOT_AVAILABLE) : "too little data";
};

const TOKEN_SERIES = [
  { key: "inputTokens", label: "Input" },
  { key: "outputTokens", label: "Output" },
  { key: "cacheReadTokens", label: "Cache read" },
  { key: "cacheWriteTokens", label: "Cache write" },
] as const;

const modelSpec = (weeks: readonly TrendWeek[]): CardSpec => {
  const ranked = rankModels(weeks);
  const top = ranked.slice(0, TOP_MODELS);
  const rest = ranked.slice(TOP_MODELS);
  const keyOf = (model: string | null) => (model === null ? "model:" : `model:${model}`);
  const series = top.map(({ model }) => ({ key: keyOf(model), label: modelName(model) }));
  const modelOf = (key: string) => top.find(({ model }) => keyOf(model) === key)!.model;
  const hasOther = rest.some(({ total }) => total !== null);
  const otherTokens = (week: TrendWeek) => sumOrNull(rest.map(({ model }) => modelInWeek(week, model).tokens));

  return {
    charts: [
      {
        id: "model-tokens",
        unit: "tokens",
        series: hasOther ? [...series, { key: "other", label: OTHER_MODELS, other: true }] : series,
        value: (week, key) => (key === "other" ? otherTokens(week) : modelInWeek(week, modelOf(key)).tokens),
      },
      {
        id: "model-sessions",
        unit: "sessions",
        series,
        value: (week, key) => modelInWeek(week, modelOf(key)).sessions,
      },
    ],
    columns: ["Model", "Tokens", "Share of tokens", "Sessions", "Share of sessions"],
    rows: (week) => {
      const total = sumOrNull(week.models.map((entry) => entry.tokens));
      const rows = ranked.map(({ model }) => {
        const { tokens, sessions } = modelInWeek(week, model);
        return [
          modelName(model),
          number(tokens),
          share(tokens, total),
          number(sessions),
          ofSessions(sessions, week.sessions),
        ];
      });
      if (!hasOther) return rows;
      // The line of the tokens chart, so that its tooltip values are in the table too.
      const tokens = otherTokens(week);
      return [...rows, [OTHER_MODELS, number(tokens), share(tokens, total), NO_SUCH_FIGURE, NO_SUCH_FIGURE]];
    },
  };
};

const hookSpec = (weeks: readonly TrendWeek[]): CardSpec => {
  const known = weeks.filter((week) => week.complete && week.hooks !== null);
  // Known and 0 in every complete week: one line stands for both charts. Null is "not available", not "none".
  const noRuns = known.length > 0 && known.every((week) => week.hooks === 0);
  // The week in progress is in the table, so the line may not claim the whole period when that week has runs.
  const noRunsLine = weeks.some((week) => (week.hooks ?? 0) > 0)
    ? "No hook runs recorded in a complete week yet."
    : "No hook runs recorded in this period.";
  const runs: ChartSpec = {
    id: "hook-runs",
    unit: "recorded hook runs",
    series: [{ key: "hooks", label: "Recorded hook runs" }],
    value: (week) => week.hooks,
  };
  const rate: ChartSpec = {
    id: "hook-failure-rate",
    unit: "failure rate",
    format: "percent",
    series: [{ key: "rate", label: "Failure rate" }],
    value: (week) => rateOf(week.hooks, week.hookFailures),
    emptyReason: (complete) =>
      complete.some((week) => (week.hooks ?? 0) > 0) ? "Too little data: a week needs 100 hook runs." : null,
  };

  return {
    charts: noRuns ? [{ ...runs, value: () => null, emptyReason: () => noRunsLine }] : [runs, rate],
    columns: ["Recorded hook runs", "Failed", "Failure rate"],
    rows: (week) => [[number(week.hooks), number(week.hookFailures), rateText(week.hooks, week.hookFailures)]],
  };
};

const SPECS: Record<ChartCardId, (weeks: readonly TrendWeek[]) => CardSpec> = {
  tokens: () => ({
    charts: [
      {
        id: "tokens",
        unit: "tokens",
        series: [...TOKEN_SERIES],
        value: (week, key) => week[key as (typeof TOKEN_SERIES)[number]["key"]],
      },
    ],
    columns: [...TOKEN_SERIES.map((series) => series.label), "Of which reasoning"],
    rows: (week) => [[...TOKEN_SERIES.map((series) => number(week[series.key])), number(week.reasoningTokens)]],
  }),
  models: modelSpec,
  sessions: () => ({
    charts: [
      {
        id: "sessions",
        unit: "sessions",
        series: [{ key: "sessions", label: "Sessions" }],
        value: (week) => week.sessions,
      },
    ],
    columns: ["Sessions"],
    rows: (week) => [[number(week.sessions)]],
  }),
  tools: () => ({
    charts: [
      {
        id: "failure-rate",
        unit: "failure rate",
        format: "percent",
        series: [{ key: "rate", label: "Failure rate" }],
        value: (week) => rateOf(week.toolCalls, week.toolFailures),
        emptyReason: (complete) =>
          complete.some((week) => (week.toolCalls ?? 0) > 0) ? "Too little data: a week needs 100 tool calls." : null,
      },
    ],
    columns: ["Tool calls", "Failed", "Failure rate"],
    rows: (week) => [[number(week.toolCalls), number(week.toolFailures), rateText(week.toolCalls, week.toolFailures)]],
  }),
  hooks: hookSpec,
  skills: () => ({
    charts: [
      {
        id: "skills",
        unit: "invocations",
        series: [
          { key: "skillInvocations", label: "Skill invocations" },
          { key: "subagentInvocations", label: "Subagent invocations" },
        ],
        value: (week, key) => week[key as "skillInvocations" | "subagentInvocations"],
      },
    ],
    columns: ["Skill invocations", "Sessions with a skill", "Subagent invocations", "Sessions with a subagent"],
    rows: (week) => [
      [
        number(week.skillInvocations),
        ofSessions(week.sessionsWithSkills, week.sessions),
        number(week.subagentInvocations),
        ofSessions(week.sessionsWithSubagents, week.sessions),
      ],
    ],
  }),
  harness: () => ({
    charts: [
      {
        id: "harness",
        unit: "share of sessions",
        format: "percent",
        series: [{ key: "share", label: "Share of sessions" }],
        value: (week) =>
          week.harnessSessions === null || !week.sessions ? null : week.harnessSessions / week.sessions,
      },
    ],
    columns: ["Sessions with the harness in effect", "Share of sessions"],
    rows: (week) => [[ofSessions(week.harnessSessions, week.sessions), share(week.harnessSessions, week.sessions)]],
  }),
};

/** Whether a source has any week with stored sessions in the answer. */
export const hasStoredWeek = (source: TrendSource | undefined): source is TrendSource =>
  source !== undefined && source.weeks.some((week) => week.sessions !== null);

/**
 * The charts and table of one card for one source. Charts hold complete weeks only; a week without rows is a gap. The
 * table holds every week, the one in progress included.
 */
export const buildCard = (id: ChartCardId, source: TrendSource, withYear: boolean): CardModel => {
  const spec = SPECS[id](source.weeks);
  const complete = source.weeks.filter((week) => week.complete);

  const charts = spec.charts.map((chart): ChartModel => {
    const points = complete.map((week) => ({
      weekId: week.week,
      label: formatDay(weekMonday(week.week), withYear),
      otherKey: week.sessions === null && underOtherKey(source, week),
      values: Object.fromEntries(
        chart.series.map(({ key }) => [key, week.sessions === null ? null : chart.value(week, key)]),
      ),
    }));
    const drawn = points.some((point) => Object.values(point.values).some((value) => value !== null));
    const emptyReason = drawn
      ? null
      : complete.length === 0
        ? "No complete week yet."
        : (chart.emptyReason?.(complete) ?? "Not available in this period.");
    return {
      id: chart.id,
      unit: chart.unit,
      format: chart.format ?? "number",
      series: chart.series,
      points,
      emptyReason,
    };
  });

  const rows = source.weeks.flatMap((week): TableRowModel[] => {
    const label = weekLabel(source, week, withYear);
    if (week.sessions === null) {
      const note = underOtherKey(source, week) ? "Stored under another project key" : "No stored sessions";
      return [{ key: week.week, week: label, note, cells: [] }];
    }
    return spec.rows(week).map((cells, index) => ({ key: `${week.week}-${index}`, week: label, note: null, cells }));
  });

  return { charts, table: { columns: spec.columns, rows } };
};

// Names -----------------------------------------------------------------------------------------------------------------

/** The consent states in which a permission still shows what it covers. */
const SHOWN_STATES: readonly NamesData["usageHistory"][] = ["given", "new-text-pending", "new-text-declined"];

/** `unavailable` when the history is not visible, `off` when names may not be shown, else `names`. */
export const namesState = (data: NamesData): "stopped" | "unavailable" | "off" | "names" => {
  if (data.stopped) return "stopped";
  if (!SHOWN_STATES.includes(data.usageHistory) || data.clearPending || data.storeUnreadable) return "unavailable";
  return SHOWN_STATES.includes(data.agentNames) ? "names" : "off";
};

/**
 * "Names kept for x of y skill invocations.", when the names add up to less than the counter of the kind. Plugins have
 * no counter, so they have no such line.
 */
export const coverageLine = ({ kind, invocations, names }: NameKind): string | null => {
  if (names === null || invocations === null) return null;
  const kept = names.reduce((sum, name) => sum + name.invocations, 0);
  if (kept >= invocations) return null;
  const noun = invocations === 1 ? "invocation" : "invocations";
  return `Names kept for ${formatNumber(kept)} of ${formatNumber(invocations)} ${kind} ${noun}.`;
};
