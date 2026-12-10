/// <reference types="node" />
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { expect, it } from "vitest";

const css = readFileSync(resolve(process.cwd(), "src/index.css"), "utf8").replaceAll("\r\n", "\n");

// The browser draws native parts (date picker button, scrollbars) from color-scheme, so it must follow the theme.
const declarations = (selector: string) => {
  const start = css.indexOf(`\n${selector} {`);
  expect(start, `${selector} rule`).toBeGreaterThan(-1);
  return css.slice(start, css.indexOf("}", start));
};

it("tells the browser the light theme is light", () => {
  expect(declarations(":root")).toContain("color-scheme: light");
});

it("tells the browser the dark theme is dark", () => {
  expect(declarations(".dark")).toContain("color-scheme: dark");
});
