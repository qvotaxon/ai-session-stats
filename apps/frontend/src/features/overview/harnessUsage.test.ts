import { describe, expect, it } from "vitest";
import { usageText } from "./harnessUsage";

const row = (overrides: Partial<Parameters<typeof usageText>[0]> = {}) => ({
  directInvocations: 0,
  activations: 0,
  contractActivations: 0,
  hookPathActivations: 0,
  ...overrides,
});

describe("usageText", () => {
  it.each([
    ["version line only", { activations: 4, contractActivations: 4 }, "4 starts"],
    ["singular", { activations: 1, contractActivations: 1 }, "1 start"],
    ["a mix", { activations: 5, contractActivations: 3, hookPathActivations: 2 }, "5 starts (2 inferred)"],
    ["install path only", { activations: 2, hookPathActivations: 2 }, "2 starts (inferred)"],
    ["install path only, singular", { activations: 1, hookPathActivations: 1 }, "1 start (inferred)"],
    ["no split", { activations: 2 }, "2 starts"],
    ["skill calls only", { directInvocations: 3 }, "3 skill calls"],
    ["skill calls only, singular", { directInvocations: 1 }, "1 skill call"],
    [
      "starts and skill calls",
      { activations: 4, contractActivations: 4, directInvocations: 3 },
      "4 starts, 3 skill calls",
    ],
    [
      "starts and skill calls, singular",
      { activations: 1, contractActivations: 1, directInvocations: 1 },
      "1 start, 1 skill call",
    ],
    [
      "both with inferred",
      { activations: 5, contractActivations: 3, hookPathActivations: 2, directInvocations: 3 },
      "5 starts (2 inferred), 3 skill calls",
    ],
    [
      "thousands",
      { activations: 1500, contractActivations: 1200, hookPathActivations: 300 },
      "1,500 starts (300 inferred)",
    ],
    ["thousands, skill calls", { directInvocations: 2048 }, "2,048 skill calls"],
    ["all zero", {}, "0 starts"],
  ])("%s", (_name, counts, expected) => {
    expect(usageText(row(counts))).toBe(expected);
  });

  it("says inferred if and only if install-path starts exist, and skill call if and only if direct invocations exist", () => {
    for (const hookPathActivations of [0, 2]) {
      for (const directInvocations of [0, 3]) {
        const text = usageText(
          row({ activations: 5, contractActivations: 5 - hookPathActivations, hookPathActivations, directInvocations }),
        );
        expect(text.includes("inferred")).toBe(hookPathActivations > 0);
        expect(text.includes("skill call")).toBe(directInvocations > 0);
      }
    }
  });
});
