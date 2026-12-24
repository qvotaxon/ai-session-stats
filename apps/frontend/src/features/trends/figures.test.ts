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

  it("buildCard_MoreThanFourModels_SumsTheRestAsOtherInTheTokensChartAndTable", () => {
    const five = [model("a", 50), model("b", 40), model("c", 30), model("d", 20), model("e", 10), model(null, 7)];
    const card = buildCard("models", source([week({ models: five })]), false);

    const [tokens, sessions] = card.charts;
    expect(tokens.series.map((series) => series.label)).toEqual(["a", "b", "c", "d", "Other models"]);
    expect(tokens.points[0].values.other).toBe(17);
    expect(sessions.series.map((series) => series.label)).toEqual(["a", "b", "c", "d"]);
    expect(card.table.rows.map((row) => row.cells[0])).toContain("Model not recorded");
    expect(card.table.rows.at(-1)!.cells).toEqual(["Other models", "17", "10.8%", "—", "—"]);
  });

  it.each([
    ["FourModels", ["a", "b", "c", "d"].map((name) => model(name, 1))],
    ["OtherWithoutTokens", ["a", "b", "c", "d"].map((name) => model(name, 1)).concat(model("e", null))],
  ])("buildCard_%s_DrawsNoOtherLine", (_, models) => {
    const card = buildCard("models", source([week({ models })]), false);
    expect(card.charts[0].series.map((series) => series.key)).not.toContain("other");
    expect(card.table.rows.map((row) => row.cells[0])).not.toContain("Other models");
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

describe("buildCard figures", () => {
  // Every field has its own value, so a card that reads another field shows it.
  const figures = week({
    sessions: 14,
    inputTokens: 100,
    outputTokens: 200,
    cacheReadTokens: 300,
    cacheWriteTokens: 400,
    reasoningTokens: 50,
    models: [model("a", 750, 9), model("b", 250, 4)],
    toolCalls: 200,
    toolFailures: 8,
    skillInvocations: 12,
    sessionsWithSkills: 6,
    subagentInvocations: 5,
    sessionsWithSubagents: 3,
    harnessSessions: 7,
  });
  const card = (id: Parameters<typeof buildCard>[0]) => buildCard(id, source([figures]), false);
  const cells = (id: Parameters<typeof buildCard>[0]) => card(id).table.rows.map((row) => row.cells);

  it("buildCard_Tokens_ShowsEachTypeInChartAndTable", () => {
    expect(card("tokens").charts[0].points[0].values).toEqual({
      inputTokens: 100,
      outputTokens: 200,
      cacheReadTokens: 300,
      cacheWriteTokens: 400,
    });
    expect(cells("tokens")).toEqual([["100", "200", "300", "400", "50"]]);
  });

  it("buildCard_Models_DividesByTheTokensAndSessionsOfTheWeek", () => {
    const [tokens, sessions] = card("models").charts;
    expect(tokens.points[0].values).toEqual({ "model:a": 750, "model:b": 250 });
    expect(sessions.points[0].values).toEqual({ "model:a": 9, "model:b": 4 });
    expect(cells("models")).toEqual([
      ["a", "750", "75%", "9", "9 of 14 sessions"],
      ["b", "250", "25%", "4", "4 of 14 sessions"],
    ]);
  });

  it("buildCard_Sessions_ShowsTheSessionsOfTheWeek", () => {
    expect(card("sessions").charts[0].points[0].values).toEqual({ sessions: 14 });
    expect(cells("sessions")).toEqual([["14"]]);
  });

  it("buildCard_Tools_ShowsCallsFailuresAndRate", () => {
    expect(card("tools").charts[0].points[0].values).toEqual({ rate: 0.04 });
    expect(cells("tools")).toEqual([["200", "8", "4%"]]);
  });

  it("buildCard_Skills_KeepsSkillsAndSubagentsApart", () => {
    expect(card("skills").charts[0].points[0].values).toEqual({ skillInvocations: 12, subagentInvocations: 5 });
    expect(cells("skills")).toEqual([["12", "6 of 14 sessions", "5", "3 of 14 sessions"]]);
  });

  it("buildCard_Harness_ShowsTheShareOfSessionsWithTheHarness", () => {
    expect(card("harness").charts[0].points[0].values).toEqual({ share: 0.5 });
    expect(cells("harness")).toEqual([["7 of 14 sessions", "50%"]]);
  });
});

describe("buildCard hooks", () => {
  const hooks = (...weeks: Parameters<typeof source>[0]) => buildCard("hooks", source(weeks), false);

  it("buildCard_Hooks_ShowsRecordedRunsFailuresAndRate", () => {
    const card = hooks(week({ hooks: 200, hookFailures: 6 }));

    expect(card.charts.map((chart) => [chart.unit, chart.points[0].values])).toEqual([
      ["recorded hook runs", { hooks: 200 }],
      ["failure rate", { rate: 0.03 }],
    ]);
    expect(card.table.columns).toEqual(["Recorded hook runs", "Failed", "Failure rate"]);
    expect(card.table.rows[0].cells).toEqual(["200", "6", "3%"]);
  });

  it("buildCard_HooksHundredRuns_HasARate", () => {
    const card = hooks(week({ hooks: 100, hookFailures: 1 }));

    expect(card.charts[1].points[0].values).toEqual({ rate: 0.01 });
  });

  it("buildCard_HooksUnderHundredRuns_KeepsTheRunsChartAndSaysTooLittleData", () => {
    const card = hooks(week({ hooks: 99, hookFailures: 1 }));

    expect(card.charts[0].emptyReason).toBeNull();
    expect(card.charts[1].emptyReason).toBe("Too little data: a week needs 100 hook runs.");
    expect(card.table.rows[0].cells).toEqual(["99", "1", "too little data"]);
  });

  it("buildCard_HooksNoRunsInAnyCompleteWeek_SaysSoOnceAndKeepsTheTable", () => {
    const none = { hooks: 0, hookFailures: 0 };
    const card = hooks(week(none), gap("2026-W50"), week({ week: "2026-W51", complete: false, hooks: 5 }));

    expect(card.charts.map((chart) => chart.emptyReason)).toEqual(["No hook runs recorded in a complete week yet."]);
    expect(card.table.rows[0].cells).toEqual(["0", "0", "not available"]);
    expect(card.table.rows[2]).toMatchObject({ week: "This week so far", cells: ["5", "0", "too little data"] });
  });

  it("buildCard_HooksNoRunsInAnyWeek_SaysNoneInThisPeriod", () => {
    const none = { hooks: 0, hookFailures: 0 };
    const card = hooks(week(none), week({ week: "2026-W50", complete: false, ...none }));

    expect(card.charts.map((chart) => chart.emptyReason)).toEqual(["No hook runs recorded in this period."]);
  });

  it("buildCard_HooksOneWeekWithoutRuns_IsZeroRunsAndAGapInTheRate", () => {
    const card = hooks(week({ hooks: 0, hookFailures: 0 }), week({ week: "2026-W50", hooks: 100, hookFailures: 0 }));

    expect(card.charts[0].points.map((point) => point.values.hooks)).toEqual([0, 100]);
    expect(card.charts[1].points.map((point) => point.values.rate)).toEqual([null, 0]);
  });

  it("buildCard_HooksNotAvailable_NeverReadsAsZero", () => {
    const card = hooks(week({ hooks: null, hookFailures: null }));

    expect(card.charts.map((chart) => chart.emptyReason)).toEqual([
      "Not available in this period.",
      "Not available in this period.",
    ]);
    expect(card.table.rows[0].cells).toEqual(["not available", "not available", "not available"]);
  });
});
