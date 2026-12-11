import { readFileSync } from "node:fs";
import { join } from "node:path";
import { expect, it } from "vitest";

// Decisions of the design system that live in one line of source (docs/design-system), pinned so they cannot
// drift back from what the documents say.
const read = (...parts: string[]) => readFileSync(join(import.meta.dirname, ...parts), "utf8");

it("shows toasts at the bottom right, as components.md says, so they never cover the top bar buttons", () => {
  expect(read("App.tsx")).toMatch(/<Toaster position="bottom-right"/);
});

it("sizes the log text from the density scale, not a fixed 11.5 px", () => {
  const css = read("index.css");
  expect(css).toMatch(/--font-size-code:\s*calc\(var\(--font-size-base\) - 1\.5px\)/);
  for (const file of [
    read("features", "application-log", "components", "LogTable.tsx"),
    read("pages", "ApplicationLogPage.tsx"),
  ]) {
    expect(file).toContain("text-[length:var(--font-size-code)]");
    expect(file).not.toContain("11.5px");
  }
});
