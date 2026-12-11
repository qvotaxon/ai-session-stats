import { describe, expect, it } from "vitest";
import { recallScroll, rememberScroll, scrollMemorySize } from "./scrollMemory";

describe("scrollMemory", () => {
  it("recalls a position per filter set, and 0 for an unknown one", () => {
    rememberScroll("a", 120);
    rememberScroll("b", 40);
    expect(recallScroll("a")).toBe(120);
    expect(recallScroll("b")).toBe(40);
    expect(recallScroll("never")).toBe(0);
  });

  it("keeps only the last 20 filter sets, dropping the least recently used", () => {
    rememberScroll("first", 1);
    for (let i = 0; i < 25; i++) rememberScroll(`set-${i}`, i + 1);
    expect(scrollMemorySize()).toBe(20);
    expect(recallScroll("first")).toBe(0);
    expect(recallScroll("set-24")).toBe(25);
  });
});
