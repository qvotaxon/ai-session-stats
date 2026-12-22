import { describe, expect, it } from "vitest";
import { trendsSchema } from "./api";
import { answer, source, week } from "./testData";

describe("trendsSchema", () => {
  it("parse_FullAnswerWithoutHeldSessions_Accepts", () => {
    expect(trendsSchema.parse(answer())).toEqual(answer());
  });

  it("parse_NullFigures_StayNull", () => {
    const parsed = trendsSchema.parse(answer({ sources: [source([week({ toolCalls: null })])] }));
    expect(parsed.sources[0].weeks[0].toolCalls).toBeNull();
  });

  it.each(["sessions", "inputTokens", "toolCalls", "harnessSessions"] as const)(
    "parse_Missing_%s_Refuses",
    (field) => {
      const incomplete: Record<string, unknown> = { ...week() };
      delete incomplete[field];
      const data = { ...answer(), sources: [{ ...source([]), weeks: [incomplete] }] };
      expect(trendsSchema.safeParse(data).success).toBe(false);
    },
  );

  it("parse_UnknownConsentState_Refuses", () => {
    expect(trendsSchema.safeParse({ ...answer(), usageHistory: "maybe" }).success).toBe(false);
  });
});
