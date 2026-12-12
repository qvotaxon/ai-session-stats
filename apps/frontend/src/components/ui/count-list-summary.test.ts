import { describe, expect, it } from "vitest";
import { countListSummary } from "./count-list-summary";

describe("countListSummary", () => {
  it("names a missing count as not available, never as a zero", () => {
    expect(
      countListSummary([
        { name: "Main agent", count: 31 },
        { name: "Subagents", count: null },
      ]),
    ).toBe("Main agent 31, Subagents not available");
  });
});
