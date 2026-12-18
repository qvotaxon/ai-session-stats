import { describe, expect, it } from "vitest";
import { makeDetail } from "@/common/testSetup/fixtures";
import { sessionDetailSchema } from "./schemas";

const parseTurns = (turns: Record<string, number>) => sessionDetailSchema.parse({ ...makeDetail(), turns }).turns;

describe("sessionDetailSchema turns", () => {
  it("reads a response without subagentAssistant as null, never as 0", () => {
    expect(parseTurns({ user: 3, assistant: 9, interruptions: 1 }).subagentAssistant).toBeNull();
  });

  it("keeps a subagentAssistant of 0", () => {
    expect(parseTurns({ user: 3, assistant: 9, interruptions: 1, subagentAssistant: 0 }).subagentAssistant).toBe(0);
  });

  it("keeps a positive subagentAssistant", () => {
    expect(parseTurns({ user: 3, assistant: 9, interruptions: 1, subagentAssistant: 19 }).subagentAssistant).toBe(19);
  });
});

describe("sessionDetailSchema guards.permissionDenialsByDecider", () => {
  const parseGuards = (extra: Record<string, unknown>) =>
    sessionDetailSchema.parse({ ...makeDetail(), guards: { ...makeDetail().guards, ...extra } }).guards;

  it("parses a payload without the key, and the field is undefined", () => {
    const withoutKey = { ...makeDetail().guards } as Record<string, unknown>;
    delete withoutKey.permissionDenialsByDecider;
    expect(
      sessionDetailSchema.parse({ ...makeDetail(), guards: withoutKey }).guards.permissionDenialsByDecider,
    ).toBeUndefined();
  });

  it("parses null as null", () => {
    expect(parseGuards({ permissionDenialsByDecider: null }).permissionDenialsByDecider).toBeNull();
  });

  it("parses the object as given", () => {
    expect(
      parseGuards({ permissionDenialsByDecider: { person: 1, automatic: 2, notRecorded: 3 } })
        .permissionDenialsByDecider,
    ).toEqual({
      person: 1,
      automatic: 2,
      notRecorded: 3,
    });
  });
});
