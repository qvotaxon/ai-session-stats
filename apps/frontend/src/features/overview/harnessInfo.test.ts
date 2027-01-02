import { describe, expect, it } from "vitest";
import { labelled, listUnder, section, strings } from "@/common/testSetup/metricsDoc";
import { PRIVACY_TEXT } from "@/components/ui/metric-info";
import {
  healthEventAttributionInfo,
  hookFailuresInfo,
  sessionEvidenceInfo,
  sessionsPerVersionInfo,
  usageInfo,
  versionEvidenceInfo,
} from "./harnessInfo";

describe.each([
  ["Version evidence and session health", versionEvidenceInfo],
  ["Usage", usageInfo],
  ["Session evidence", sessionEvidenceInfo],
  ["Health-event attribution", healthEventAttributionInfo],
  ["Hook failures", hookFailuresInfo],
  ["Sessions per version", sessionsPerVersionInfo],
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
