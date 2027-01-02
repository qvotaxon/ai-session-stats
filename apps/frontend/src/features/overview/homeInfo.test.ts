import { describe, expect, it } from "vitest";
import { labelled, listUnder, section, strings } from "@/common/testSetup/metricsDoc";
import { PRIVACY_TEXT } from "@/components/ui/metric-info";
import {
  claudeAllowanceInfo,
  recentSessionsInfo,
  sessionsActiveInfo,
  sessionsIndexedInfo,
  tokensRecordedInfo,
  toolFailuresInfo,
} from "./homeInfo";

describe.each([
  ["Sessions active", sessionsActiveInfo, "transcripts"],
  ["Sessions indexed", sessionsIndexedInfo, "transcripts"],
  ["Tokens recorded", tokensRecordedInfo, "transcripts"],
  ["Tool failures", toolFailuresInfo, "transcripts"],
  ["Claude allowance", claudeAllowanceInfo, "claude-status-line"],
  ["Recently active sessions", recentSessionsInfo, "transcripts"],
] as const)("the %s info dialog", (title, info, source) => {
  const body = section(`### ${title}, info dialog`);

  it("has the title, lead and callout of docs/metrics.md", () => {
    expect(labelled(body, "**Title:**")).toBe(info.title);
    expect(labelled(body, "**Lead:**")).toBe(info.lead);
    expect(labelled(body, "**Callout:**")).toBe(info.callout);
  });

  it("has every list and the formula of docs/metrics.md, in the same order", () => {
    expect(listUnder(body, "**Use it to**")).toEqual(info.useItTo);
    expect(listUnder(body, "**What the terms mean**")).toEqual(info.terms.map((t) => `**${t.term}:** ${t.meaning}`));
    expect(listUnder(body, "**About the data**")).toEqual(info.aboutTheData);
    expect(listUnder(body, "**Reading the figures**")).toEqual(info.readingTheFigures);
    expect(listUnder(body, "**How it is calculated**")).toEqual([
      ...info.howItIsCalculated,
      `Formula: \`${info.formula}\``,
    ]);
  });

  it("uses no internal jargon", () => {
    const text = strings(info).join("\n").toLowerCase();
    for (const word of ["activation", "contract", "hookpath", "observation"]) {
      expect(text).not.toContain(word);
    }
  });

  it("takes its privacy sentence from its data source", () => {
    expect(info.source).toBe(source);
    expect(PRIVACY_TEXT[info.source]).toBeDefined();
  });
});
