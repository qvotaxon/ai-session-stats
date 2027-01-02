import { describe, expect, it } from "vitest";
import { section } from "@/common/testSetup/metricsDoc";
import { PRIVACY_TEXT } from "./metric-info";

describe("the privacy sentences", () => {
  const rules = section("## Rules for every metric").join("\n");

  it.each(Object.entries(PRIVACY_TEXT))("states the %s sentence verbatim in docs/metrics.md", (_source, sentence) => {
    expect(rules).toContain(sentence);
  });
});
