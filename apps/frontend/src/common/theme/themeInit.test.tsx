import { readFileSync } from "node:fs";
import { join } from "node:path";
import { render } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ThemeProvider } from "./ThemeProvider";

// public/theme-init.js runs from index.html before the app bundle (the CSP allows no inline script), so the dark
// theme is on <html> at first paint. These tests run the shipped file, not a copy of its logic.
const frontend = join(import.meta.dirname, "..", "..", "..");
const script = readFileSync(join(frontend, "public", "theme-init.js"), "utf8");

const setOsDark = (dark: boolean) =>
  vi.spyOn(window, "matchMedia").mockImplementation(
    (query) =>
      ({
        matches: dark && query === "(prefers-color-scheme: dark)",
        media: query,
        addEventListener: () => undefined,
        removeEventListener: () => undefined,
      }) as unknown as MediaQueryList,
  );

const runScript = () => new Function(script)();
const isDark = () => document.documentElement.classList.contains("dark");

const SCENARIOS: { name: string; stored: string | null; osDark: boolean; dark: boolean }[] = [
  { name: "stored dark on a light OS", stored: "dark", osDark: false, dark: true },
  { name: "stored light on a dark OS", stored: "light", osDark: true, dark: false },
  { name: "stored system on a dark OS", stored: "system", osDark: true, dark: true },
  { name: "nothing stored on a dark OS", stored: null, osDark: true, dark: true },
  { name: "nothing stored on a light OS", stored: null, osDark: false, dark: false },
  { name: "corrupt value on a dark OS", stored: '{"theme":', osDark: true, dark: true },
  { name: "corrupt value on a light OS", stored: "DARK", osDark: false, dark: false },
];

describe("theme-init.js", () => {
  beforeEach(() => {
    document.documentElement.classList.remove("dark");
    window.localStorage.clear();
  });
  afterEach(() => {
    vi.restoreAllMocks();
    document.documentElement.classList.remove("dark");
    window.localStorage.clear();
  });

  it.each(SCENARIOS)("$name", ({ stored, osDark, dark }) => {
    if (stored !== null) window.localStorage.setItem("si-theme", stored);
    setOsDark(osDark);

    runScript();

    expect(isDark()).toBe(dark);
  });

  it.each(SCENARIOS)("leaves the same class as ThemeProvider: $name", ({ stored, osDark }) => {
    if (stored !== null) window.localStorage.setItem("si-theme", stored);
    setOsDark(osDark);
    runScript();
    const beforeMount = isDark();

    render(<ThemeProvider>{null}</ThemeProvider>);

    expect(isDark()).toBe(beforeMount);
  });

  it("follows the OS when storage cannot be read", () => {
    vi.spyOn(Storage.prototype, "getItem").mockImplementation(() => {
      throw new DOMException("blocked", "SecurityError");
    });
    setOsDark(true);

    runScript();

    expect(isDark()).toBe(true);
  });

  it("stays light when neither storage nor matchMedia can be read", () => {
    vi.spyOn(Storage.prototype, "getItem").mockImplementation(() => {
      throw new DOMException("blocked", "SecurityError");
    });
    vi.spyOn(window, "matchMedia").mockImplementation(() => {
      throw new Error("not available");
    });

    expect(runScript).not.toThrow();
    expect(isDark()).toBe(false);
  });

  it("only reads: it writes no storage and makes no request", () => {
    const setItem = vi.spyOn(Storage.prototype, "setItem");
    const fetchSpy = vi.fn();
    vi.stubGlobal("fetch", fetchSpy);
    const beacon = vi.fn();
    Object.defineProperty(navigator, "sendBeacon", { value: beacon, configurable: true });
    setOsDark(true);

    runScript();

    expect(setItem).not.toHaveBeenCalled();
    expect(fetchSpy).not.toHaveBeenCalled();
    expect(beacon).not.toHaveBeenCalled();
    expect(script).not.toMatch(/fetch|XMLHttpRequest|sendBeacon|WebSocket|document\.cookie|setItem/);
    vi.unstubAllGlobals();
  });
});

/** The script elements of a document that have no (or an empty) src, that is the inline ones. */
const inlineScripts = (markup: string) =>
  [...new DOMParser().parseFromString(markup, "text/html").querySelectorAll("script")].filter(
    (element) => !element.getAttribute("src")?.trim(),
  );

describe("index.html", () => {
  const html = readFileSync(join(frontend, "index.html"), "utf8");

  it("loads theme-init.js as a plain script before the app bundle, with no inline script", () => {
    const init = html.indexOf('<script src="/theme-init.js"></script>');
    const bundle = html.indexOf('<script type="module" src="/src/main.tsx"></script>');

    expect(init).toBeGreaterThan(-1);
    expect(init).toBeLessThan(bundle);
    expect(inlineScripts(html)).toEqual([]);
  });

  // The backend CSP has no 'unsafe-inline' for scripts, so a script element without a src never runs. The check
  // parses the HTML instead of matching tags with a regex, so case, spacing and attribute order cannot hide one.
  it.each([
    ["an uppercase inline script", "<SCRIPT>alert(1)</SCRIPT>"],
    ["a mixed case inline script", "<ScRiPt type='module'>alert(1)</ScRiPt >"],
    ["an inline script with spaces and a line break", "<script\n  type=module >alert(1)</script>"],
    ["an empty src", '<script src="">alert(1)</script>'],
  ])("flags %s", (_name, markup) => {
    expect(inlineScripts(`<html><head>${markup}</head></html>`)).toHaveLength(1);
  });

  it("accepts scripts that have a src, in any case", () => {
    expect(inlineScripts('<SCRIPT SRC="/a.js"></SCRIPT><script type=module src = "/b.js"></script>')).toEqual([]);
  });
});
