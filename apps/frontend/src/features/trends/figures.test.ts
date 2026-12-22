import { describe, expect, it } from "vitest";
import { buildCard, crossesYear, modelInWeek, pageState, rankModels, rateText } from "./figures";
import type { TrendsData } from "./api";
import { answer, gap, source, week } from "./testData";

const model = (name: string | null, tokens: number | null, sessions = 1) => ({ model: name, tokens, sessions });

describe("pageState", () => {
  const nothing: Partial<TrendsData> = { projects: [], sessionsWithoutProjectName: [], sources: [] };

  it.each([
    ["clearPending", { clearPending: true }],
    ["clearPending", { clearPending: true, usageHistory: "declined" }],
    ["off", { clearPending: true, usageHistory: "withdrawn" }],
    ["off", { usageHistory: "not-asked" }],
    ["noRecord", { usageHistory: "record-unreadable" }],
    ["storeUnreadable", { storeUnreadable: true }],
    ["waiting", nothing],
    ["empty", { ...nothing, heldSessions: 0 }],
    ["empty", { ...nothing, usageHistory: "new-text-pending" }],
    ["figures", { sources: [] }],
  ] as [string, Partial<TrendsData>][])("pageState_%s_%o", (state, overrides) => {
    expect(pageState(answer(overrides))).toBe(state);
  });
});

describe("rateText", () => {
  it.each([
    [0, 0, "not available"],
    [null, null, "not available"],
    [99, 9, "too little data"],
    [100, 5, "5%"],
  ])("rateText_%s_calls", (calls, failures, text) => {
    expect(rateText(calls, failures)).toBe(text);
  });
});

describe("models", () => {
  const weeks = [week({ models: [model(null, 5), model("b", 5), model("a", 5), model("c", null)] })];

  it("rankModels_TiesAndMissingTokens_SortsAToZWithoutTokensLast", () => {
    expect(rankModels(weeks).map((entry) => entry.model)).toEqual(["a", "b", null, "c"]);
  });

  it("modelInWeek_NotListed_IsZeroWithTokenValuesAndNotAvailableWithout", () => {
    expect(modelInWeek(week(), "x")).toEqual({ tokens: 0, sessions: 0 });
    expect(modelInWeek(week({ models: [model("a", null)] }), "x")).toEqual({ tokens: null, sessions: 0 });
    expect(modelInWeek(gap("2026-W49"), "x")).toEqual({ tokens: null, sessions: null });
  });

  it("buildCard_MoreThanFourModels_SumsTheRestAsOtherInTheTokensChartOnly", () => {
    const five = [model("a", 50), model("b", 40), model("c", 30), model("d", 20), model("e", 10), model(null, 7)];
    const card = buildCard("models", source([week({ models: five })]), false);

    const [tokens, sessions] = card.charts;
    expect(tokens.series.map((series) => series.label)).toEqual(["a", "b", "c", "d", "Other models"]);
    expect(tokens.points[0].values.other).toBe(17);
    expect(sessions.series.map((series) => series.label)).toEqual(["a", "b", "c", "d"]);
    expect(card.table.rows.map((row) => row.cells[0])).toContain("Model not recorded");
  });

  it.each([
    ["FourModels", ["a", "b", "c", "d"].map((name) => model(name, 1))],
    ["OtherWithoutTokens", ["a", "b", "c", "d"].map((name) => model(name, 1)).concat(model("e", null))],
  ])("buildCard_%s_DrawsNoOtherLine", (_, models) => {
    const card = buildCard("models", source([week({ models })]), false);
    expect(card.charts[0].series.map((series) => series.key)).not.toContain("other");
  });
});

describe("buildCard", () => {
  it("buildCard_WeekWithoutRows_IsAGapAndSaysSoInTheTable", () => {
    const card = buildCard("sessions", source([week(), gap("2026-W50")]), false);

    expect(card.charts[0].points[1].values.sessions).toBeNull();
    expect(card.table.rows[1]).toMatchObject({ week: "Week of 7 Dec", note: "No stored sessions", cells: [] });
  });

  it("buildCard_WeekInProgress_IsInTheTableAndNotInTheChart", () => {
    const card = buildCard("sessions", source([week(), week({ week: "2026-W50", complete: false })]), false);

    expect(card.charts[0].points.map((point) => point.weekId)).toEqual(["2026-W49"]);
    expect(card.table.rows[1].week).toBe("This week so far");
  });

  it("buildCard_HistoryStartsOnAThursday_SaysFromInTheTable", () => {
    const card = buildCard("sessions", source([week()], { historyFrom: "2026-12-03" }), false);

    expect(card.charts[0].points).toHaveLength(1);
    expect(card.table.rows[0].week).toBe("Week of 30 Nov, from 3 Dec");
  });

  it("buildCard_WeekUnderAnotherProjectKey_IsMarkedAndNamed", () => {
    const other = { otherProjectKeys: [{ from: "2026-11-30", to: "2026-12-06" }] };
    const card = buildCard("sessions", source([gap("2026-W49"), week({ week: "2026-W50" })], other), false);

    expect(card.charts[0].points.map((point) => point.otherKey)).toEqual([true, false]);
    expect(card.table.rows[0].note).toBe("Stored under another project key");
  });

  it.each([
    ["only the week in progress", [week({ complete: false })], "No complete week yet."],
    ["too few tool calls", [week({ toolCalls: 99 })], "Too little data: a week needs 100 tool calls."],
    ["no tool calls", [week({ toolCalls: 0, toolFailures: 0 })], "Not available in this period."],
  ])("buildCard_%s_SaysWhyThereIsNoChartAndKeepsTheTable", (_, weeks, reason) => {
    const card = buildCard("tools", source(weeks), false);

    expect(card.charts[0].emptyReason).toBe(reason);
    expect(card.table.rows).toHaveLength(1);
  });

  it("crossesYear_WeeksOfTwoYears_PutsTheYearInTheLabels", () => {
    const two = source([week({ week: "2026-W53" }), week({ week: "2027-W01" })]);

    expect(crossesYear([two])).toBe(true);
    expect(buildCard("sessions", two, true).table.rows[1].week).toBe("Week of 4 Jan 2027");
  });
});
