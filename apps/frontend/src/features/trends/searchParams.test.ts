import { describe, expect, it } from "vitest";
import { DEFAULT_TRENDS_SEARCH, rangeFrom, trendsSearchSchema } from "./searchParams";

describe("rangeFrom", () => {
  it.each([
    ["a Monday", new Date(2026, 11, 21), "4w", "2026-11-23"],
    ["a Sunday", new Date(2026, 11, 27), "4w", "2026-11-23"],
    ["around New Year", new Date(2027, 0, 1), "4w", "2026-11-30"],
    ["twelve weeks", new Date(2026, 11, 22), "12w", "2026-09-28"],
  ] as const)("rangeFrom_%s_IsAMondayThatManyWeeksBack", (_, today, range, from) => {
    expect(rangeFrom(range, today)).toBe(from);
  });

  it("rangeFrom_All_SendsNoDate", () => {
    expect(rangeFrom("all", new Date(2026, 11, 22))).toBeUndefined();
  });
});

describe("trendsSearchSchema", () => {
  it("parse_Empty_GivesBothAndTwelveWeeks", () => {
    expect(trendsSearchSchema.parse({})).toEqual(DEFAULT_TRENDS_SEARCH);
  });

  it("parse_InvalidValues_FallBack", () => {
    expect(trendsSearchSchema.parse({ source: "other", project: "not-a-hash", range: "1d" })).toEqual(
      DEFAULT_TRENDS_SEARCH,
    );
  });

  it.each(["a".repeat(63), "a".repeat(65), `${"a".repeat(63)}g`])("parse_Project_%s_IsDropped", (project) => {
    expect(trendsSearchSchema.parse({ project }).project).toBeUndefined();
  });

  it("parse_SixtyFourHexCharacters_KeepsTheProject", () => {
    expect(trendsSearchSchema.parse({ project: "0a".repeat(32) }).project).toBe("0a".repeat(32));
  });
});
