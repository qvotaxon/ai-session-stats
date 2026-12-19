import { describe, expect, it } from "vitest";
import metrics from "../../../../../docs/metrics.md?raw";
import { PRIVACY_TEXT, type MetricInfo } from "@/components/ui/metric-info";
import { usageInfo, versionEvidenceInfo } from "./harnessInfo";

const lines = (text: string) => text.replace(/\r\n/g, "\n").split("\n");

/** The lines of a `##` or `###` section, from its heading up to the next `##` or `###`. */
const section = (heading: string): string[] => {
  const all = lines(metrics);
  const start = all.findIndex((line) => line === heading);
  if (start < 0) throw new Error(`docs/metrics.md has no section "${heading}"`);
  const length = all.slice(start + 1).findIndex((line) => /^#{2,3} /.test(line));
  return all.slice(start, length < 0 ? undefined : start + 1 + length);
};

/** The `- ` lines under a bold label such as `**Use it to**`, up to the next blank line. */
const listUnder = (body: string[], label: string): string[] => {
  const start = body.findIndex((line) => line === label);
  if (start < 0) return [];
  const items: string[] = [];
  for (const line of body.slice(start + 1)) {
    if (!line.startsWith("- ")) break;
    items.push(line.slice(2));
  }
  return items;
};

const labelled = (body: string[], label: string): string | undefined =>
  body.find((line) => line.startsWith(`${label} `))?.slice(label.length + 1);

const strings = (info: MetricInfo): string[] => [
  info.title,
  info.lead,
  ...(info.callout ? [info.callout] : []),
  ...info.useItTo,
  ...info.terms.flatMap((t) => [t.term, t.meaning]),
  ...info.aboutTheData,
  ...info.readingTheFigures,
  ...info.howItIsCalculated,
  ...(info.formula ? [info.formula] : []),
];

describe.each([
  ["Version evidence and session health", versionEvidenceInfo],
  ["Usage", usageInfo],
])("the %s info dialog", (title, info) => {
  const body = section(`### ${title}, info dialog`);

  it("has the title, lead and callout of docs/metrics.md", () => {
    expect(labelled(body, "**Title:**")).toBe(info.title);
    expect(labelled(body, "**Lead:**")).toBe(info.lead);
    expect(labelled(body, "**Callout:**")).toBe(info.callout);
  });

  it("has every list in docs/metrics.md, in the same order", () => {
    expect(listUnder(body, "**Use it to**")).toEqual(info.useItTo);
    expect(listUnder(body, "**What the terms mean**")).toEqual(info.terms.map((t) => `**${t.term}:** ${t.meaning}`));
    expect(listUnder(body, "**About the data**")).toEqual(info.aboutTheData);
    expect(listUnder(body, "**Reading the figures**")).toEqual(info.readingTheFigures);
    const how = listUnder(body, "**How it is calculated**");
    expect(how.filter((item) => !item.startsWith("Formula: "))).toEqual(info.howItIsCalculated);
  });

  it("has the formula of docs/metrics.md", () => {
    expect(info.formula).toBeDefined();
    expect(listUnder(body, "**How it is calculated**")).toContain(`Formula: \`${info.formula}\``);
  });

  it("uses no internal jargon", () => {
    const text = strings(info).join("\n").toLowerCase();
    for (const word of ["activation", "contract", "hookpath", "observation"]) {
      expect(text).not.toContain(word);
    }
  });

  it("takes its privacy sentence from your own transcripts", () => {
    expect(info.source).toBe("transcripts");
  });
});

describe("the privacy sentence", () => {
  it("appears verbatim in the rules for every metric", () => {
    expect(section("## Rules for every metric").join("\n")).toContain(PRIVACY_TEXT.transcripts);
  });
});
