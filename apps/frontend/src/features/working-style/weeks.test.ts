import { describe, expect, it } from "vitest";
import { formatWeekOf, formatWeekSpan, formatWeekStart } from "./weeks";

describe("ISO week dates", () => {
  it.each([
    ["2026-W50", "7 Dec"],
    ["2026-W01", "29 Dec"],
    ["2027-W01", "4 Jan"],
    ["2020-W53", "28 Dec"],
  ])("puts the Monday of %s on %s", (weekId, monday) => {
    expect(formatWeekStart(weekId)).toBe(monday);
    expect(formatWeekOf(weekId)).toBe(`Week of ${monday}`);
  });

  it.each([
    [new Date(2026, 11, 16), "14 to 16 Dec"],
    [new Date(2026, 11, 14), "14 Dec"],
    [new Date(2026, 0, 3), "29 Dec to 3 Jan"],
  ])("gives the span to %s as dates only", (today, span) => {
    expect(formatWeekSpan(today.getMonth() === 0 ? "2026-W01" : "2026-W51", today)).toBe(span);
  });

  it("rejects text that is not a week id", () => {
    expect(() => formatWeekOf("last week")).toThrow();
  });
});
