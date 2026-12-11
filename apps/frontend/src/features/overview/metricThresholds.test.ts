import { describe, expect, it } from "vitest";
import {
  allowanceLevel,
  failurePercent,
  hasEnoughSample,
  hookFailureLevel,
  MIN_SAMPLE,
  toolFailureLevel,
} from "./metricThresholds";

describe("allowanceLevel (remaining %)", () => {
  it.each([
    [100, "none"],
    [50, "none"],
    [25.1, "none"],
    [25.06, "none"],
    [25.04, "warning"],
    [25, "warning"],
    [24.9, "warning"],
    [10.1, "warning"],
    [10.06, "warning"],
    [10.04, "destructive"],
    [10, "destructive"],
    [9.9, "destructive"],
    [0, "destructive"],
  ])("%s%% remaining is %s", (remaining, level) => {
    expect(allowanceLevel(remaining)).toBe(level);
  });

  it("gives no level for a value that is not a number", () => {
    expect(allowanceLevel(Number.NaN)).toBe("none");
  });
});

describe("hasEnoughSample", () => {
  it("needs at least 100", () => {
    expect(MIN_SAMPLE).toBe(100);
    expect(hasEnoughSample(99)).toBe(false);
    expect(hasEnoughSample(100)).toBe(true);
  });
});

describe("toolFailureLevel (warning from 5%, at least 100 calls, never destructive)", () => {
  it("decides on the percentage as shown with one decimal: 4.94% is plain, 4.96% shows as 5.0% and warns", () => {
    expect(toolFailureLevel(5, 100)).toBe("warning");
    expect(toolFailureLevel(494, 10_000)).toBe("none");
    expect(toolFailureLevel(496, 10_000)).toBe("warning");
    expect(toolFailureLevel(499, 10_000)).toBe("warning");
    expect(toolFailureLevel(500, 10_000)).toBe("warning");
    expect(toolFailureLevel(4, 100)).toBe("none");
  });

  it("stays neutral below 100 calls even at a high rate, and counts from 100", () => {
    expect(toolFailureLevel(99, 99)).toBe("none");
    expect(toolFailureLevel(5, 99)).toBe("none");
    expect(toolFailureLevel(5, 100)).toBe("warning");
  });

  it("is never destructive, however high the rate", () => {
    expect(toolFailureLevel(100, 100)).toBe("warning");
  });

  it("is neutral for the owner's observed baseline", () => {
    expect(toolFailureLevel(20, 903)).toBe("none");
    expect(toolFailureLevel(13, 540)).toBe("none");
    expect(toolFailureLevel(11, 204)).toBe("warning");
  });

  it("is neutral with no calls", () => {
    expect(toolFailureLevel(0, 0)).toBe("none");
  });
});

describe("hookFailureLevel (warning from 2%, at least 100 runs, never destructive)", () => {
  it("decides on the percentage as shown with one decimal: 1.94% is plain, 1.96% shows as 2.0% and warns", () => {
    expect(hookFailureLevel(2, 100)).toBe("warning");
    expect(hookFailureLevel(194, 10_000)).toBe("none");
    expect(hookFailureLevel(196, 10_000)).toBe("warning");
    expect(hookFailureLevel(199, 10_000)).toBe("warning");
    expect(hookFailureLevel(200, 10_000)).toBe("warning");
    expect(hookFailureLevel(1, 100)).toBe("none");
  });

  it("stays neutral below 100 runs and counts from 100", () => {
    expect(hookFailureLevel(3, 99)).toBe("none");
    expect(hookFailureLevel(2, 99)).toBe("none");
    expect(hookFailureLevel(2, 100)).toBe("warning");
    expect(hookFailureLevel(1, 100)).toBe("none");
  });

  it("is neutral for the owner's observed baseline", () => {
    expect(hookFailureLevel(8, 903)).toBe("none");
    expect(hookFailureLevel(0, 411)).toBe("none");
    expect(hookFailureLevel(0, 123)).toBe("none");
  });
});

describe("failurePercent", () => {
  it("is the share in percent, or null without a total", () => {
    expect(failurePercent(11, 204)).toBe(5.4);
    expect(failurePercent(496, 10_000)).toBe(5);
    expect(failurePercent(0, 0)).toBeNull();
  });
});
