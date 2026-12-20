import { describe, expect, it } from "vitest";
import { buildSeriesState, formatTooLittleData, singleWeekState, type SeriesInput, type WeekPoint } from "./comparison";

const base = { unit: "tokens", minimum: 20, sampleUnit: "prompts" };

/** A complete week that meets its minimum. */
const week = (n: number, value: number, sample = 30): WeekPoint => ({
  weekId: `2026-W${String(n).padStart(2, "0")}`,
  complete: true,
  value,
  sample,
  meetsMinimum: true,
});

/** A complete week below its minimum: the API sends no value (a gap). */
const thin = (n: number, sample = 12): WeekPoint => ({
  weekId: `2026-W${String(n).padStart(2, "0")}`,
  complete: true,
  value: null,
  sample,
  meetsMinimum: false,
});

const progress = (n: number, value: number | null, sample: number, meetsMinimum = true): WeekPoint => ({
  weekId: `2026-W${String(n).padStart(2, "0")}`,
  complete: false,
  value,
  sample,
  meetsMinimum,
});

const input = (weeks: WeekPoint[], overrides: Partial<SeriesInput> = {}): SeriesInput => ({
  ...base,
  weeks,
  range: 13,
  comparison: true,
  showInProgress: true,
  ...overrides,
});

/** Compared week 100 and earlier weeks 1, 2, 3, 10: the median of the four is 2.5. */
const fourEarlier = [week(1, 1), week(2, 2), week(3, 3), week(4, 10), week(5, 100, 25)];

describe("buildSeriesState: the compared week", () => {
  it("compares the last complete week with the median of at least 4 earlier weeks with data", () => {
    const state = buildSeriesState(input(fourEarlier));
    expect(state.compared).toStrictEqual({
      kind: "comparison",
      weekId: "2026-W05",
      value: 100,
      unit: "tokens",
      sample: 25,
      median: 2.5,
      difference: 97.5,
      arrow: "up",
      basis: { earlierWeeks: 4 },
    });
  });

  it("keeps the value, with the count of weeks missing, when fewer than 4 earlier weeks have data", () => {
    const state = buildSeriesState(input([week(1, 1), week(2, 2), week(3, 3), week(5, 100, 25)]));
    expect(state.compared).toStrictEqual({
      kind: "value",
      weekId: "2026-W05",
      value: 100,
      unit: "tokens",
      sample: 25,
      noComparison: { have: 3, need: 4 },
    });
    expect(state.chart.median).toBeNull();
  });

  it("counts an earlier week with data by meetsMinimum, not by a non-null value", () => {
    const fake: WeekPoint = { ...thin(3), value: 999 };
    const state = buildSeriesState(input([week(1, 1), week(2, 2), fake, week(4, 10), week(5, 100)]));
    expect(state.compared).toMatchObject({ kind: "value", noComparison: { have: 3, need: 4 } });
  });

  it("states what is missing when the last complete week is below its minimum, also with history", () => {
    const state = buildSeriesState(input([...fourEarlier.slice(0, 4), thin(5, 12)]));
    expect(state.compared).toStrictEqual({
      kind: "tooLittleData",
      weekId: "2026-W05",
      have: 12,
      need: 20,
      sampleUnit: "prompts",
    });
    expect(state.chart.median).toBeNull();
  });

  it("is not available, with its own reason, before the first complete week", () => {
    const state = buildSeriesState(input([progress(6, 5000, 3, false)]));
    expect(state.compared).toStrictEqual({ kind: "notAvailable", reason: "noCompleteWeek" });
    expect(state.chart).toStrictEqual({ points: [], median: null });
    expect(state.rows).toStrictEqual([]);
    expect(state.inProgress).toStrictEqual({
      kind: "tooLittleData",
      weekId: "2026-W06",
      have: 3,
      need: 20,
      sampleUnit: "prompts",
    });
  });

  it("never gives a card without a comparison the comparison state", () => {
    const state = buildSeriesState(input(fourEarlier, { comparison: false }));
    expect(state.compared).toStrictEqual({
      kind: "value",
      weekId: "2026-W05",
      value: 100,
      unit: "tokens",
      sample: 25,
    });
    expect(state.chart.median).toBeNull();
  });

  it("uses the mean of the two middle values as the median of an even count", () => {
    const state = buildSeriesState(input(fourEarlier));
    expect(state.compared.kind === "comparison" && state.compared.median).toBe(2.5);
  });

  it("uses the middle value as the median of an odd count", () => {
    const state = buildSeriesState(input([week(1, 5), week(2, 1), week(3, 9), week(4, 3), week(5, 7), week(6, 4)]));
    expect(state.compared).toMatchObject({ kind: "comparison", median: 5 });
  });

  it.each([
    { value: 10, median: 5, difference: 5, arrow: "up" },
    { value: 2, median: 5, difference: -3, arrow: "down" },
    { value: 5, median: 5, difference: 0, arrow: "flat" },
  ])("gives a signed difference of $difference and the arrow $arrow", ({ value, median, difference, arrow }) => {
    const earlier = [1, 2, 3, 4].map((n) => week(n, median));
    const state = buildSeriesState(input([...earlier, week(5, value)]));
    expect(state.compared).toMatchObject({ kind: "comparison", difference, arrow });
  });
});

describe("buildSeriesState: the range", () => {
  const long = Array.from({ length: 30 }, (_, i) => week(i + 1, 10 + i));

  it.each([
    { range: 8 as const, earlier: 7 },
    { range: 13 as const, earlier: 12 },
    { range: 26 as const, earlier: 25 },
  ])("counts at most $earlier earlier weeks for $range weeks", ({ range, earlier }) => {
    const state = buildSeriesState(input(long, { range }));
    expect(state.compared).toMatchObject({ kind: "comparison", basis: { earlierWeeks: earlier } });
    expect(state.chart.points).toHaveLength(earlier + 1);
    expect(state.rows).toHaveLength(earlier + 1);
  });

  it("counts every complete week before the compared week for All", () => {
    const state = buildSeriesState(input(long, { range: "all" }));
    expect(state.compared).toMatchObject({ basis: { earlierWeeks: 29 } });
  });

  it("ignores weeks outside the range and leaves the week in progress outside the count", () => {
    const weeks = [...Array.from({ length: 8 }, (_, i) => week(i + 1, 10)), progress(9, 50, 25)];
    const state = buildSeriesState(input(weeks, { range: 8 }));
    expect(state.compared).toMatchObject({ weekId: "2026-W08", basis: { earlierWeeks: 7 } });
    expect(state.chart.points.map((p) => p.weekId)).not.toContain("2026-W09");
  });

  it("never lets the week in progress be the compared week or an earlier week, also when it is newest and meets its minimum", () => {
    const state = buildSeriesState(input([...fourEarlier, progress(6, 1_000_000, 40)]));
    expect(state.compared).toMatchObject({ weekId: "2026-W05", median: 2.5 });
    expect(state.chart.points.map((p) => p.weekId)).toStrictEqual([
      "2026-W01",
      "2026-W02",
      "2026-W03",
      "2026-W04",
      "2026-W05",
    ]);
  });
});

describe("buildSeriesState: the chart and the rows", () => {
  it("draws one flat median, equal to the compared median, and no per-week median", () => {
    const state = buildSeriesState(input([...fourEarlier.slice(0, 2), thin(3), ...fourEarlier.slice(3)]));
    // Weeks 1, 2, 4 have data: 3 earlier weeks, so there is no comparison and no line.
    expect(state.chart.median).toBeNull();

    const withGap = buildSeriesState(input([week(0, 4), ...fourEarlier.slice(0, 2), thin(3), ...fourEarlier.slice(3)]));
    expect(withGap.compared).toMatchObject({ kind: "comparison", median: 3 });
    expect(withGap.chart.median).toBe(3);
    for (const point of withGap.chart.points) expect(Object.keys(point).sort()).toStrictEqual(["value", "weekId"]);
  });

  it("makes an earlier week below its minimum a gap (null, never 0) with a row that says what is missing", () => {
    const state = buildSeriesState(input([...fourEarlier.slice(0, 2), thin(3, 7), ...fourEarlier.slice(3)]));
    expect(state.chart.points.find((p) => p.weekId === "2026-W03")).toStrictEqual({ weekId: "2026-W03", value: null });
    expect(state.rows.find((r) => r.weekId === "2026-W03")).toStrictEqual({
      weekId: "2026-W03",
      kind: "tooLittleData",
      have: 7,
      need: 20,
      sampleUnit: "prompts",
    });
    expect(state.rows.find((r) => r.weekId === "2026-W02")).toStrictEqual({
      weekId: "2026-W02",
      kind: "value",
      value: 2,
      sample: 30,
    });
  });
});

describe("buildSeriesState: the week in progress", () => {
  it("is null while its sample is 0", () => {
    expect(buildSeriesState(input([...fourEarlier, progress(6, null, 0, false)])).inProgress).toBeNull();
  });

  it("shows its first value below the minimum as an N of M, with nothing else", () => {
    const state = buildSeriesState(input([...fourEarlier, progress(6, null, 1, false)]));
    expect(state.inProgress).toStrictEqual({
      kind: "tooLittleData",
      weekId: "2026-W06",
      have: 1,
      need: 20,
      sampleUnit: "prompts",
    });
  });

  it("shows its value and sample at or above the minimum, with no median, difference or basis", () => {
    const state = buildSeriesState(input([...fourEarlier, progress(6, 18400, 23)]));
    expect(state.inProgress).toStrictEqual({
      kind: "value",
      weekId: "2026-W06",
      value: 18400,
      unit: "tokens",
      sample: 23,
    });
  });

  it("is null for a card that does not show it, also when the input holds one", () => {
    const state = buildSeriesState(input([...fourEarlier, progress(6, 5, 40)], { showInProgress: false }));
    expect(state.inProgress).toBeNull();
  });
});

describe("no tone", () => {
  it("has no key for tone or colour in any part, and none for a comparison inside the week in progress", () => {
    const state = buildSeriesState(input([...fourEarlier, progress(6, 5, 40)]));
    const keys = (value: unknown): string[] =>
      value !== null && typeof value === "object"
        ? Object.entries(value).flatMap(([key, inner]) => [key, ...keys(inner)])
        : [];
    expect(keys(state).filter((key) => /tone|colou?r|status|better|worse|score/i.test(key))).toStrictEqual([]);
    expect(Object.keys(state.inProgress ?? {}).sort()).toStrictEqual(["kind", "sample", "unit", "value", "weekId"]);
  });
});

describe("formatTooLittleData", () => {
  it("is the one text for the compared week, a row and the week in progress", () => {
    const fixture = { have: 3, need: 20, sampleUnit: "prompts" };
    const text = formatTooLittleData(fixture);
    expect(text).toBe("too little data, 3 of 20 prompts");

    const complete = buildSeriesState(input([...fourEarlier.slice(0, 4), thin(5, 3)]));
    const inProgress = buildSeriesState(input([...fourEarlier, progress(6, null, 3, false)]));
    const row = complete.rows.at(-1);
    expect(complete.compared.kind === "tooLittleData" && formatTooLittleData(complete.compared)).toBe(text);
    expect(row?.kind === "tooLittleData" && formatTooLittleData(row)).toBe(text);
    expect(inProgress.inProgress?.kind === "tooLittleData" && formatTooLittleData(inProgress.inProgress)).toBe(text);
  });
});

describe("singleWeekState", () => {
  it("is not available, with the no-complete-week reason, when the API returns no week", () => {
    expect(singleWeekState({ kind: "share", week: null })).toStrictEqual({
      kind: "notAvailable",
      reason: "noCompleteWeek",
    });
    expect(singleWeekState({ kind: "categoryRows", week: null })).toStrictEqual({
      kind: "notAvailable",
      reason: "noCompleteWeek",
    });
  });

  it("gives the effort share below 5 rated sessions exactly the N of 5 fact", () => {
    expect(singleWeekState({ kind: "share", week: { weekId: "2026-W50", ratedSessions: 4 } })).toStrictEqual({
      kind: "tooLittleData",
      weekId: "2026-W50",
      have: 4,
      need: 5,
      sampleUnit: "rated sessions",
    });
  });

  it("gives the effort share at 5 rated sessions its counts and n of m", () => {
    const state = singleWeekState({
      kind: "share",
      week: {
        weekId: "2026-W50",
        ratedSessions: 5,
        sessions: 9,
        counts: { smooth: 3, someFriction: 1, hardGoing: 1 },
      },
    });
    expect(state).toStrictEqual({
      kind: "value",
      weekId: "2026-W50",
      share: {
        ratedSessions: 5,
        sessions: 9,
        segments: [
          { rating: "smooth", count: 3 },
          { rating: "someFriction", count: 1 },
          { rating: "hardGoing", count: 1 },
        ],
      },
    });
  });

  it("treats a withheld count at 5 or more rated sessions as not available", () => {
    expect(singleWeekState({ kind: "share", week: { weekId: "2026-W50", ratedSessions: 6 } })).toStrictEqual({
      kind: "notAvailable",
      reason: "incomplete",
    });
  });

  it("splits categories at 100 runs, with counts only below", () => {
    const state = singleWeekState({
      kind: "categoryRows",
      week: {
        weekId: "2026-W50",
        categories: [
          { category: "node:test", runs: 200, failures: 10 },
          { category: "dotnet:build", runs: 40, failures: 4 },
        ],
      },
    });
    expect(state).toStrictEqual({
      kind: "value",
      weekId: "2026-W50",
      categories: {
        top: [{ category: "node:test", runs: 200, failures: 10, rate: 0.05 }],
        below: [{ category: "dotnet:build", runs: 40, failures: 4 }],
      },
    });
  });

  it("gives an empty top list, and never tooLittleData, when no category reaches 100 runs", () => {
    const state = singleWeekState({
      kind: "categoryRows",
      week: { weekId: "2026-W50", categories: [{ category: "node:test", runs: 99, failures: 1 }] },
    });
    expect(state).toStrictEqual({
      kind: "value",
      weekId: "2026-W50",
      categories: { top: [], below: [{ category: "node:test", runs: 99, failures: 1 }] },
    });
  });

  it("has no comparison, median, difference, tone or week in progress in any output", () => {
    const state = singleWeekState({
      kind: "categoryRows",
      week: { weekId: "2026-W50", categories: [{ category: "node:test", runs: 200, failures: 10 }] },
    });
    expect(Object.keys(state).filter((k) => /median|difference|tone|inProgress|comparison/.test(k))).toStrictEqual([]);
  });
});
