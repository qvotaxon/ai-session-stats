import { render } from "@testing-library/react";
import { cloneElement, type ReactElement } from "react";
import { describe, expect, it, vi } from "vitest";
import type { ChartModel } from "../figures";
import { WeekChart } from "./WeekChart";

// jsdom has no layout, so the responsive container would give the chart no size and draw nothing.
vi.mock("recharts", async (importOriginal) => {
  const actual = await importOriginal<typeof import("recharts")>();
  return {
    ...actual,
    ResponsiveContainer: ({ children }: { children: ReactElement<{ width?: number; height?: number }> }) =>
      cloneElement(children, { width: 400, height: 160 }),
  };
});

/** One series over made-up weeks; null is a week without a value. */
const chart = (format: ChartModel["format"], values: (number | null)[]): ChartModel => ({
  id: "harness",
  unit: "made-up unit",
  format,
  series: [{ key: "share", label: "Share" }],
  points: values.map((value, index) => ({
    weekId: `2026-W${49 + index}`,
    label: `Week ${index + 1}`,
    values: { share: value },
    otherKey: false,
  })),
  emptyReason: null,
});

const yTicks = (model: ChartModel): string[] => {
  const { container } = render(<WeekChart chart={model} />);
  return [...container.querySelectorAll(".recharts-yAxis-tick-labels .recharts-cartesian-axis-tick-value")].map(
    (tick) => tick.textContent ?? "",
  );
};

describe("WeekChart y-axis", () => {
  it.each([
    ["every week 0", [0, 0, 0]],
    ["a single week 0", [0]],
    ["0 next to a gap", [0, null, 0]],
  ])("percentChart_%s_RunsFromZeroToHundredPercent", (_, values) => {
    const ticks = yTicks(chart("percent", values));

    expect(ticks.at(0)).toBe("0%");
    expect(ticks.at(-1)).toBe("100%");
  });

  it.each([
    [0.03, 0.05],
    [0.4, 0.7],
    [0.92, 0.98],
    [0.5, 1],
  ])("percentChart_Shares%dAnd%d_NeverGoesAboveHundredPercent", (first, second) => {
    const highest = Math.max(...yTicks(chart("percent", [first, second])).map((tick) => Number.parseFloat(tick)));

    expect(highest).toBeGreaterThanOrEqual(second * 100);
    expect(highest).toBeLessThanOrEqual(100);
  });

  it("percentChart_SmallShares_KeepsAnAxisThatFitsThem", () => {
    const ticks = yTicks(chart("percent", [0.03, 0.05]));

    expect(Number.parseFloat(ticks.at(-1) ?? "")).toBeLessThan(10);
  });

  it("countChart_EveryWeekZero_HasWholeNumbersOnly", () => {
    const ticks = yTicks(chart("number", [0, 0]));

    expect(ticks.length).toBeGreaterThan(0);
    expect(ticks.every((tick) => /^\d+$/.test(tick))).toBe(true);
  });
});
