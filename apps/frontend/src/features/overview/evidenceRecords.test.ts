import { describe, expect, it } from "vitest";
import { evidenceRecordsText } from "./evidenceRecords";

const row = (overrides: Partial<Parameters<typeof evidenceRecordsText>[0]> = {}) => ({
  directInvocations: 0,
  activations: 0,
  contractActivations: 0,
  hookPathActivations: 0,
  ...overrides,
});

describe("evidenceRecordsText", () => {
  it("calls only hook-path activations indirect", () => {
    expect(evidenceRecordsText(row({ activations: 2, hookPathActivations: 2 }))).toBe(
      "2 activations from the install path (indirect)",
    );
  });

  it("does not call version-line activations indirect", () => {
    const text = evidenceRecordsText(row({ activations: 3, contractActivations: 3 }));
    expect(text).toBe("3 activations from the version line");
    expect(text).not.toContain("indirect");
  });

  it("splits a mix by evidence type", () => {
    expect(evidenceRecordsText(row({ activations: 5, contractActivations: 3, hookPathActivations: 2 }))).toBe(
      "5 activations: 3 from the version line, 2 from the install path (indirect)",
    );
  });

  it("uses singular for one activation", () => {
    expect(evidenceRecordsText(row({ activations: 1, contractActivations: 1 }))).toBe(
      "1 activation from the version line",
    );
  });

  it("falls back to the total when the split does not account for it", () => {
    expect(evidenceRecordsText(row({ activations: 2 }))).toBe("2 activations");
  });

  it("reports direct invocations when there are no activations", () => {
    expect(evidenceRecordsText(row({ directInvocations: 4 }))).toBe("4 direct invocation records");
  });
});
