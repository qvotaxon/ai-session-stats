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
