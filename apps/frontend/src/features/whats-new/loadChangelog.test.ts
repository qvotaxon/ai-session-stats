import { expect, it } from "vitest";
import manifest from "../../../../../.release-please-manifest.json";
import { loadChangelog } from "./loadChangelog";

it("loads and parses the bundled changelog on demand", async () => {
  const { releases, summarise } = await loadChangelog();
  expect(releases[0]?.version).toBe(manifest["."]);
  expect(typeof summarise).toBe("function");
});
