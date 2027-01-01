import { describe, expect, it } from "vitest";
import { reportRunSchema } from "./schemas";

const run = {
  id: "run",
  sessionId: "session",
  version: 1,
  status: "cancelled",
  cli: "copilot",
  startedAt: "2026-10-01T10:00:00Z",
};

describe("reportRunSchema", () => {
  it.each(["notStarted", "deleted", "notConfirmed"])("keeps the saved copy state %s", (savedCopy) => {
    expect(reportRunSchema.parse({ ...run, savedCopy }).savedCopy).toBe(savedCopy);
  });

  it.each([
    ["null", { ...run, savedCopy: null }],
    ["absent", run],
  ])("reads a saved copy state that is %s as null", (_, answer) => {
    expect(reportRunSchema.parse(answer).savedCopy).toBeNull();
  });
});
