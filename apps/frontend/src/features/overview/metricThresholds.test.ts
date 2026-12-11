import { describe, expect, it } from "vitest";
import {
  allowanceLevel,
  failureRateText,
  failureTenths,
  formatTenths,
  hasEnoughSample,
  hookFailureLevel,
  MIN_SAMPLE,
  remainingTenths,
  toolFailureLevel,
} from "./metricThresholds";

const levelForUsed = (used: number) => allowanceLevel(remainingTenths(used));

describe("remainingTenths", () => {
  it("is the share left in tenths of a percent, rounded half up, clamped to 0 to 100%", () => {
    expect(remainingTenths(25)).toBe(750);
    expect(remainingTenths(75.05)).toBe(250); // 24.95% left shows as 25%
    expect(remainingTenths(74.95)).toBe(251); // 25.05% left shows as 25.1%
    expect(remainingTenths(90.05)).toBe(100); // 9.95% left shows as 10%
    expect(remainingTenths(89.95)).toBe(101); // 10.05% left shows as 10.1%
    // The used percentage is read to hundredths first: this step is what makes a three-decimal value round correctly.
    expect(remainingTenths(64.15)).toBe(359); // 35.85% left shows as 35.9%, not 35.8%
    expect(remainingTenths(74.954)).toBe(251); // read as 74.95 used: 25.05% left shows as 25.1%, not 25%
    expect(remainingTenths(89.954)).toBe(101); // read as 89.95 used: 10.05% left shows as 10.1%, not 10%
    expect(levelForUsed(74.954)).toBe("none");
    expect(levelForUsed(89.954)).toBe("warning");
    expect(remainingTenths(105)).toBe(0);
    expect(remainingTenths(-3)).toBe(1000);
    expect(remainingTenths(Number.NaN)).toBe(0);
  });
});

describe("allowanceLevel (remaining share as shown: warning at 25% or less, destructive at 10% or less)", () => {
  it.each([
    [0, "none"],
    [50, "none"],
    [74.9, "none"], // 25.1% left
    [74.95, "none"], // 25.05% left shows as 25.1%
    [75, "warning"], // 25% left
    [75.05, "warning"], // 24.95% left shows as 25%
    [75.1, "warning"], // 24.9% left
    [89.9, "warning"], // 10.1% left
    [89.95, "warning"], // 10.05% left shows as 10.1%
    [90, "destructive"], // 10% left
    [90.05, "destructive"], // 9.95% left shows as 10%
    [90.1, "destructive"], // 9.9% left
    [100, "destructive"],
  ])("%s%% used is %s", (used, level) => {
    expect(levelForUsed(used)).toBe(level);
  });
});

describe("hasEnoughSample", () => {
  it("needs at least 100", () => {
    expect(MIN_SAMPLE).toBe(100);
    expect(hasEnoughSample(99)).toBe(false);
    expect(hasEnoughSample(100)).toBe(true);
  });
});

describe("failureTenths (round half up, integer arithmetic)", () => {
  it("rounds every midpoint up and everything else to the nearest tenth", () => {
    expect(failureTenths(99, 2000)).toBe(50); // 4.95%
    expect(failureTenths(989, 20_000)).toBe(49); // 4.945%
    expect(failureTenths(39, 2000)).toBe(20); // 1.95%
    expect(failureTenths(389, 20_000)).toBe(19); // 1.945%
    expect(failureTenths(1, 8)).toBe(125); // 12.5%
    expect(failureTenths(11, 204)).toBe(54);
    expect(failureTenths(0, 5)).toBe(0);
    expect(failureTenths(0, 0)).toBeNull();
  });
});

describe("formatTenths and failureRateText (one format everywhere)", () => {
  it("keeps one decimal where needed and drops a trailing .0", () => {
    expect(formatTenths(0)).toBe("0%");
    expect(formatTenths(5)).toBe("0.5%");
    expect(formatTenths(50)).toBe("5%");
    expect(formatTenths(54)).toBe("5.4%");
    expect(formatTenths(1000)).toBe("100%");
    expect(failureRateText(11, 204)).toBe("5.4%");
    expect(failureRateText(99, 2000)).toBe("5%");
    expect(failureRateText(0, 0)).toBeNull();
  });
});

describe("toolFailureLevel (warning from 5%, at least 100 calls, never destructive)", () => {
  it("decides on the percentage as shown, with the same half-up rule at the midpoint", () => {
    expect(toolFailureLevel(5, 100)).toBe("warning");
    expect(toolFailureLevel(4, 100)).toBe("none");
    expect(toolFailureLevel(494, 10_000)).toBe("none"); // 4.94%
    expect(toolFailureLevel(989, 20_000)).toBe("none"); // 4.945% shows as 4.9%
    expect(toolFailureLevel(99, 2000)).toBe("warning"); // 4.95% shows as 5%
    expect(toolFailureLevel(496, 10_000)).toBe("warning");
    expect(toolFailureLevel(499, 10_000)).toBe("warning");
    expect(toolFailureLevel(500, 10_000)).toBe("warning");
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
  it("decides on the percentage as shown, with the same half-up rule at the midpoint", () => {
    expect(hookFailureLevel(2, 100)).toBe("warning");
    expect(hookFailureLevel(1, 100)).toBe("none");
    expect(hookFailureLevel(194, 10_000)).toBe("none"); // 1.94%
    expect(hookFailureLevel(389, 20_000)).toBe("none"); // 1.945% shows as 1.9%
    expect(hookFailureLevel(39, 2000)).toBe("warning"); // 1.95% shows as 2%
    expect(hookFailureLevel(196, 10_000)).toBe("warning");
    expect(hookFailureLevel(199, 10_000)).toBe("warning");
    expect(hookFailureLevel(200, 10_000)).toBe("warning");
  });

  it("stays neutral below 100 runs and counts from 100", () => {
    expect(hookFailureLevel(3, 99)).toBe("none");
    expect(hookFailureLevel(2, 99)).toBe("none");
    expect(hookFailureLevel(2, 100)).toBe("warning");
  });

  it("is neutral for the owner's observed baseline", () => {
    expect(hookFailureLevel(8, 903)).toBe("none");
    expect(hookFailureLevel(0, 411)).toBe("none");
    expect(hookFailureLevel(0, 123)).toBe("none");
  });
});
