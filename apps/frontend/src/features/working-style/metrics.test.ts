import { describe, expect, it } from "vitest";
import metricsMd from "../../../../../docs/metrics.md?raw";
import { METRICS, type MetricEntry } from "./metrics";

const lines = metricsMd.replace(/\r\n/g, "\n").split("\n");

/** The lines of a `###` section of docs/metrics.md, from its heading up to the next heading. */
const section = (heading: string): string[] => {
  const start = lines.findIndex((line) => line === `### ${heading}`);
  if (start < 0) throw new Error(`docs/metrics.md has no section "${heading}"`);
  const length = lines.slice(start + 1).findIndex((line) => /^#{2,3} /.test(line));
  return lines.slice(start + 1, length < 0 ? undefined : start + 1 + length);
};

const field = (heading: string, label: string): string => {
  const line = section(heading).find((l) => l.startsWith(`- **${label}:**`));
  if (line === undefined) throw new Error(`"${heading}" has no ${label} line`);
  return line.slice(`- **${label}:** `.length);
};

/** The items of a Unit field: split at commas and semicolons outside parentheses, without the final period. */
const unitItems = (text: string): string[] => {
  const items: string[] = [];
  let depth = 0;
  let current = "";
  for (const char of text.replace(/\.$/, "")) {
    if (char === "(") depth++;
    if (char === ")") depth--;
    if (depth === 0 && (char === "," || char === ";")) {
      items.push(current.trim());
      current = "";
    } else current += char;
  }
  items.push(current.trim());
  return items;
};

/** The sample number of a Minimum field: the one after "(b)" for part b, else the first number in the field. */
const minimumNumber = (text: string, part: MetricEntry["part"]): number => {
  const match = part === "b" ? /\(b\)\s*(\d+)/.exec(text) : /\d+/.exec(text);
  if (!match) throw new Error(`no minimum number in "${text}"`);
  return Number(match[1] ?? match[0]);
};

const dropParentheticals = (text: string) => text.replace(/\([^()]*\)/g, "");

/**
 * The dimension set of a Dimensions line: the items before the first sentence that gives a reason ("No ..."). A
 * metric with two parts (permission waits) reads the part after the label of the part the card shows.
 */
const dimensionSet = (entry: MetricEntry): string[] => {
  let text = field(entry.heading, "Dimensions");
  if (entry.part === "count") {
    text = text.slice(text.indexOf("for the count of permission waits:") + "for the count of permission waits:".length);
    text = text.slice(0, text.indexOf(";"));
  } else {
    const reason = text.search(/\. No /);
    if (reason >= 0) text = text.slice(0, reason);
  }
  return dropParentheticals(text.replace(/\.$/, ""))
    .split(",")
    .map((item) => item.trim());
};

const byId = (id: string) => {
  const entry = METRICS.find((m) => m.id === id);
  if (!entry) throw new Error(`no entry ${id}`);
  return entry;
};

describe("the registry agrees with docs/metrics.md", () => {
  it.each(METRICS.map((m) => [m.id, m] as const))("%s: heading, unit, minimum and privacy source", (_id, entry) => {
    expect(lines).toContain(`### ${entry.heading}`);
    expect(unitItems(field(entry.heading, "Unit"))).toContain(entry.metricsMdUnit);
    expect(field(entry.heading, "Minimum")).toContain(entry.metricsMdMinimum);
    expect(minimumNumber(field(entry.heading, "Minimum"), entry.part)).toBe(entry.minimum);
    expect(field(entry.heading, "Privacy source")).toBe(entry.privacySource.line);
    expect(entry.privacySource.line).toContain(`\`${entry.privacySource.shown}\``);
    expect(entry.metricsMdMinimum).toContain(String(entry.minimum));
  });

  it("reads a two-part metric through its part, not the other part", () => {
    expect(byId("permission-waits").part).toBe("count");
    expect(unitItems(field("Blocked time per prompt", "Unit"))).toContain(byId("permission-waits").metricsMdUnit);
    expect(byId("permission-waits").metricsMdUnit).not.toContain("seconds");
    expect(byId("parallel-tasks").part).toBe("b");
    expect(byId("parallel-tasks").metricsMdMinimum).toBe("(b) 5 sessions");
  });

  it("has exactly the task-type dimension the Dimensions line gives (the set is parsed, not word-matched)", () => {
    for (const entry of METRICS) {
      expect(entry.taskTypeDimension, entry.id).toBe(dimensionSet(entry).includes("task type"));
    }
  });

  it("pins the cards that do not have a task-type dimension, and those that do", () => {
    const without = METRICS.filter((m) => !m.taskTypeDimension).map((m) => m.id);
    expect(without.sort()).toStrictEqual(["parallel-tasks", "permission-waits"]);
  });
});

describe("the registry holds only what the page may show", () => {
  it("holds nine entries, and none for reply time, the blocked duration, parallel work per hour or the friction label", () => {
    expect(METRICS.map((m) => m.id)).toStrictEqual([
      "context-size",
      "agent-working-time",
      "permission-waits",
      "corrections",
      "clarifying-questions",
      "searches-before-edit",
      "build-test-failures",
      "parallel-tasks",
      "effort-rating-share",
    ]);
    for (const entry of METRICS) {
      expect(entry.heading).not.toMatch(/reply time|friction/i);
      expect(entry.part === null || entry.part === "count" || entry.part === "b").toBe(true);
    }
  });

  it("holds Agent working time on neither CLI and every other entry on both", () => {
    expect(byId("agent-working-time").sources).toStrictEqual([]);
    const shown = METRICS.filter((m) => m.sources.length > 0);
    expect(shown).toHaveLength(8);
    for (const entry of shown) expect(entry.sources).toStrictEqual(["claude", "copilot"]);
  });

  it("compares for every entry except permission waits, build and test failures and the effort share", () => {
    const withoutComparison = METRICS.filter((m) => !m.comparison).map((m) => m.id);
    expect(withoutComparison.sort()).toStrictEqual(["build-test-failures", "effort-rating-share", "permission-waits"]);
    expect(byId("parallel-tasks").comparison).toBe(true);
  });

  it("shows the week in progress for every entry except the build and test rate and the effort share", () => {
    const without = METRICS.filter((m) => !m.showInProgress).map((m) => m.id);
    expect(without.sort()).toStrictEqual(["build-test-failures", "effort-rating-share"]);
  });

  it("has kind series, except the build and test rate (categoryRows) and the effort share (share)", () => {
    expect(byId("build-test-failures").kind).toBe("categoryRows");
    expect(byId("effort-rating-share").kind).toBe("share");
    expect(METRICS.filter((m) => m.kind === "series")).toHaveLength(7);
  });

  it("has no percentage in the unit of a card that shows the week in progress", () => {
    for (const entry of METRICS.filter((m) => m.showInProgress)) expect(entry.unit, entry.id).not.toContain("%");
  });
});
