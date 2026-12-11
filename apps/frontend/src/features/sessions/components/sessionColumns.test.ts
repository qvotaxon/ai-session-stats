import { describe, expect, it } from "vitest";
import { CLOSED_COLUMNS, COLUMN_WIDTH, PANEL_COLUMNS, TITLE_MIN_WIDTH, visibleColumnIds } from "./sessionColumns";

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

  // The list is 264 px narrower than the window (sidebar 224 px plus the page padding).
  it.each([1280, 1440, 1920])("the shown columns and the minimum title fit the list at a %i px window", (window) => {
    const width = window - 264;
    const shown = visibleColumnIds(width, false);
    const used =
      TITLE_MIN_WIDTH + shown.filter((id) => id !== "title").reduce((sum, id) => sum + (COLUMN_WIDTH[id] ?? 0), 0);
    expect(used).toBeLessThanOrEqual(width);
  });

  it("leaves out Hooks, Guards, Subagents and Report at 1280 px and Subagents and Report at 1440 px", () => {
    const at = (window: number) => CLOSED_COLUMNS.filter((id) => !visibleColumnIds(window - 264, false).includes(id));
    expect(at(1280)).toEqual(["hookCount", "guardCount", "subagentCount", "latestReportStatus"]);
    expect(at(1440)).toEqual(["subagentCount", "latestReportStatus"]);
    expect(at(1920)).toEqual([]);
  });

  it("only ever adds columns in the documented priority order as the list widens", () => {
    const order = [
      "durationSeconds",
      "project",
      "toolCallCount",
      "models",
      "startedAt",
      "hookCount",
      "guardCount",
      "subagentCount",
      "latestReportStatus",
    ];
    let previous = 0;
    for (let width = 400; width <= 2000; width += 8) {
      const extra = order.filter((id) => visibleColumnIds(width, false).includes(id));
      expect(extra).toEqual(order.slice(0, extra.length));
      expect(extra.length).toBeGreaterThanOrEqual(previous);
      previous = extra.length;
    }
  });
});
