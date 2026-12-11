import { readFileSync } from "node:fs";
import { join } from "node:path";
import { expect, it } from "vitest";

// WCAG 2.2 SC 1.4.11 asks 3:1 for the focus indicator against the colours next to it. The ring sits outside the
// control with a 2 px gap (inside the control for menu items), so the colours next to it are the surface it is on
// and, for items that fill a list, the highlight behind them. The numbers are in docs/design-system/foundations.md.
const css = readFileSync(join(import.meta.dirname, "index.css"), "utf8").replaceAll(/\/\*[\s\S]*?\*\//g, "");

type Rgb = [number, number, number];

const block = (selector: string): string => {
  const start = css.indexOf(`${selector} {`);
  return css.slice(start, css.indexOf("}", start));
};

const declarations = (selector: string): Record<string, string> =>
  Object.fromEntries([...block(selector).matchAll(/(--[a-z-]+):\s*([^;]+);/g)].map((match) => [match[1], match[2]]));

const clamp = (value: number) => Math.min(1, Math.max(0, value));
const encode = (linear: number) => (linear <= 0.0031308 ? 12.92 * linear : 1.055 * linear ** (1 / 2.4) - 0.055);

const oklchToRgb = (l: number, c: number, hue: number): Rgb => {
  const a = c * Math.cos((hue * Math.PI) / 180);
  const b = c * Math.sin((hue * Math.PI) / 180);
  const l_ = (l + 0.3963377774 * a + 0.2158037573 * b) ** 3;
  const m_ = (l - 0.1055613458 * a - 0.0638541728 * b) ** 3;
  const s_ = (l - 0.0894841775 * a - 1.291485548 * b) ** 3;
  return [
    4.0767416621 * l_ - 3.3077115913 * m_ + 0.2309699292 * s_,
    -1.2684380046 * l_ + 2.6097574011 * m_ - 0.3413193965 * s_,
    -0.0041960863 * l_ - 0.7034186147 * m_ + 1.707614701 * s_,
  ].map((channel) => clamp(encode(clamp(channel)))) as Rgb;
};

/** Parses oklch(...) and rgb(r g b / a%), and resolves var(--x) and a colour over a base. */
const parse = (value: string, tokens: Record<string, string>, base: Rgb): Rgb => {
  const text = value.trim();
  const reference = /^var\((--[a-z-]+)\)$/.exec(text);
  if (reference) return parse(tokens[reference[1]], tokens, base);
  const oklch = /^oklch\(([\d.]+) ([\d.]+) ([\d.]+)\)$/.exec(text);
  if (oklch) return oklchToRgb(Number(oklch[1]), Number(oklch[2]), Number(oklch[3]));
  const rgb = /^rgb\((\d+) (\d+) (\d+) \/ ([\d.]+)%\)$/.exec(text);
  if (rgb) return over([Number(rgb[1]) / 255, Number(rgb[2]) / 255, Number(rgb[3]) / 255], Number(rgb[4]) / 100, base);
  const mix = /^color-mix\(in oklab, (var\(--[a-z-]+\)) ([\d.]+)%, transparent\)$/.exec(text);
  if (mix) return over(parse(mix[1], tokens, base), Number(mix[2]) / 100, base);
  throw new Error(`Cannot parse ${text}`);
};

const over = (top: Rgb, alpha: number, base: Rgb): Rgb =>
  top.map((channel, i) => channel * alpha + base[i] * (1 - alpha)) as Rgb;

const luminance = (rgb: Rgb) => {
  const [r, g, b] = rgb.map((channel) => (channel <= 0.04045 ? channel / 12.92 : ((channel + 0.055) / 1.055) ** 2.4));
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
};

const contrast = (a: Rgb, b: Rgb) => {
  const [hi, lo] = [luminance(a), luminance(b)].sort((x, y) => y - x);
  return (hi + 0.05) / (lo + 0.05);
};

const light = declarations(":root");
const dark = { ...light, ...declarations(".dark") };

/** Every surface the ring can sit on or against: [token of the surface, overlay token laid over it, or undefined]. */
const SURFACES: [string, string | undefined][] = [
  ["--background", undefined],
  ["--card", undefined],
  ["--popover", undefined],
  ["--sidebar", undefined],
  ["--muted", undefined],
  ["--accent", undefined],
  ["--background", "--hover"],
  ["--card", "--hover"],
  ["--card", "--selection"],
  ["--background", "--selection"],
  ["--popover", "--hover"],
];

const ratios = (tokens: Record<string, string>) =>
  SURFACES.map(([surface, overlay]) => {
    const base = parse(tokens[surface], tokens, [1, 1, 1]);
    const under = overlay ? parse(tokens[overlay], tokens, base) : base;
    return {
      surface: overlay ? `${surface} + ${overlay}` : surface,
      ratio: contrast(parse("var(--ring)", tokens, base), under),
    };
  });

it.each([
  ["light", light],
  ["dark", dark],
])("keeps the focus ring at 3:1 on every surface in the %s theme", (_theme, tokens) => {
  for (const { surface, ratio } of ratios(tokens)) {
    expect(ratio, surface).toBeGreaterThanOrEqual(3);
  }
});

it("draws the ring solid: no alpha on the ring token or on the base focus rule", () => {
  expect(light["--ring"]).toBe("var(--brand)");
  expect(css).toMatch(/:focus-visible\s*\{[^}]*outline:\s*2px solid var\(--ring\)/);
  expect(css).not.toMatch(/outline-ring\/\d+/);
});
