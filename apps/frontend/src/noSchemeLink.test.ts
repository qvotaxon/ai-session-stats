import { readdirSync, readFileSync, statSync } from "node:fs";
import { join } from "node:path";
import { expect, it } from "vitest";

// ADR-0022: Session Insights never links to the app's own address scheme from a page it serves, so no page can make a
// browser ask to open an app. The settings text may name the rule, but the scheme and its address never appear.
const SCHEME = "session-insights:";
const SKIPPED_FOLDERS = new Set(["node_modules"]);
// A test file is not served, and the tests of this rule have to name the scheme.
const TEST_FILE = /\.test\.tsx?$/;

const filesUnder = (folder: string): string[] =>
  readdirSync(folder).flatMap((name) => {
    const path = join(folder, name);
    if (statSync(path).isDirectory()) return SKIPPED_FOLDERS.has(name) ? [] : filesUnder(path);
    return [path];
  });

it("has no session-insights: address in the source or in the files the app serves as they are", () => {
  const roots = [
    import.meta.dirname,
    join(import.meta.dirname, "..", "public"),
    join(import.meta.dirname, "..", "index.html"),
  ];
  const files = roots.flatMap((root) => (statSync(root).isDirectory() ? filesUnder(root) : [root]));
  expect(files.length).toBeGreaterThan(20);

  const offenders = files
    .filter((file) => !TEST_FILE.test(file))
    .filter((file) => readFileSync(file, "utf8").toLowerCase().includes(SCHEME));

  expect(offenders).toEqual([]);
});
