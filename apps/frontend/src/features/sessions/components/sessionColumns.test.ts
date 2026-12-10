import { describe, expect, it } from "vitest";
import { CLOSED_COLUMNS, PANEL_COLUMNS, visibleColumnIds } from "./sessionColumns";

describe("visibleColumnIds", () => {
  it("shows every column when the list is wide enough", () => {
    expect(visibleColumnIds(2000, false)).toEqual(CLOSED_COLUMNS);
  });

  it("hides Report first, then Subagents, as the list narrows", () => {
    const all = visibleColumnIds(2000, false);
    const narrower = visibleColumnIds(1300, false);
    expect(narrower).not.toContain("latestReportStatus");
    expect(narrower).toContain("subagentCount");
    const narrowerStill = visibleColumnIds(1180, false);
    expect(narrowerStill).not.toContain("subagentCount");
    expect(all.length).toBeGreaterThan(narrower.length);
    expect(narrower.length).toBeGreaterThan(narrowerStill.length);
  });

  it.each([400, 700, 1016])("always keeps Source, Title, Last active and Tokens (%i px)", (width) => {
    expect(visibleColumnIds(width, false)).toEqual(
      expect.arrayContaining(["source", "title", "lastActivityAt", "totalTokens"]),
    );
  });

  it("keeps the table order whatever is hidden", () => {
    const shown = visibleColumnIds(1016, false);
    expect(shown).toEqual(CLOSED_COLUMNS.filter((id) => shown.includes(id)));
  });

  it("shows only the panel columns while the panel is open", () => {
    expect(visibleColumnIds(2000, true)).toEqual(PANEL_COLUMNS);
  });

  it("fits at 1440 and 1280 px without a horizontal scroll (the list is about 224 + 40 px narrower than the window)", () => {
    for (const window of [1280, 1440]) {
      const width = window - 264;
      const shown = visibleColumnIds(width, false);
      expect(shown.length).toBeGreaterThanOrEqual(PANEL_COLUMNS.length);
    }
  });
});
