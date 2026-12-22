import { describe, expect, it } from "vitest";
import { labelled, listUnder, section, strings } from "@/common/testSetup/metricsDoc";
import { PRIVACY_TEXT } from "@/components/ui/metric-info";
import { TREND_CARD_INFO } from "./trendInfo";

describe.each(Object.values(TREND_CARD_INFO).map((info) => [info.title, info] as const))(
  "the %s info dialog",
  (title, info) => {
    const body = section(`### ${title}, info dialog`);

    it("has the title, lead and card line of docs/metrics.md", () => {
      expect(labelled(body, "**Title:**")).toBe(info.title);
      expect(labelled(body, "**Lead:**")).toBe(info.lead);
      expect(labelled(body, "**Callout:**")).toBe(info.callout);
      expect(labelled(body, "**Card line:**")).toBe(info.cardLine);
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

    it("takes its privacy sentence from the stored usage history", () => {
      expect(info.source).toBe("usage-history");
      expect(strings(info)).not.toContain("");
    });
  },
);

describe("the privacy sentence of the usage history", () => {
  it("appears verbatim in the rules for every metric", () => {
    expect(section("## Rules for every metric").join("\n")).toContain(PRIVACY_TEXT["usage-history"]);
  });
});
