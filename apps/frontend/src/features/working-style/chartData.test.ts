import { describe, expect, it } from "vitest";
import { toChartData } from "./chartData";
import seriesChartSource from "./components/SeriesChart.tsx?raw";

describe("toChartData", () => {
  const points = [
    { weekId: "2026-W48", value: 10 },
    { weekId: "2026-W49", value: null },
    { weekId: "2026-W50", value: 12 },
  ];

  it("keeps a week below its minimum as null, never 0", () => {
    expect(toChartData({ points, median: null })[1]).toStrictEqual({
      weekId: "2026-W49",
      label: "30 Nov",
      value: null,
    });
  });

  it("carries the same median on every entry, from the first week to the compared week", () => {
    const data = toChartData({ points, median: 11 });
    expect(data.map((d) => d.median)).toStrictEqual([11, 11, 11]);
    expect(data.map((d) => d.weekId)).toStrictEqual(["2026-W48", "2026-W49", "2026-W50"]);
  });

  it("has no median key at all when the card does not compare", () => {
    for (const datum of toChartData({ points, median: null })) expect("median" in datum).toBe(false);
  });

  it("does not connect across a gap", () => {
    expect(seriesChartSource).not.toContain("connectNulls");
  });
});
