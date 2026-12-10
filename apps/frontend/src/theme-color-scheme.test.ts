import { readFileSync } from "node:fs";
import { join } from "node:path";
import { expect, it } from "vitest";

const css = readFileSync(join(import.meta.dirname, "index.css"), "utf8").replaceAll(/\/\*[\s\S]*?\*\//g, "");

// The browser draws native parts (date picker button, scrollbars) from color-scheme, so it must follow the theme.
// The last declaration for a selector wins, so a later rule that flips the value must fail the test.
const colorScheme = (selector: string) => {
  const rule = new RegExp(`(?:^|[};])\\s*${selector.replace(".", "\\.")}\\s*\\{([^}]*)\\}`, "g");
  const values = [...css.matchAll(rule)].flatMap((match) => [...match[1].matchAll(/color-scheme:\s*([a-z ]+);/g)]);
  return values.at(-1)?.[1];
};

it("tells the browser the light theme is light", () => {
  expect(colorScheme(":root")).toBe("light");
});

it("tells the browser the dark theme is dark", () => {
  expect(colorScheme(".dark")).toBe("dark");
});
