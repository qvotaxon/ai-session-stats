import { describe, expect, it } from "vitest";
import { SHORTCUT_ROWS } from "@/common/keyboard/shortcuts";
import { createAppRouter } from "@/routes/routes";
import { ALL_NAV_ITEMS, CHILD_PAGES, NAV_GROUPS, SYSTEM_ITEMS, resolveLocation } from "./navItems";

describe("navigation structure", () => {
  it("places every existing page under a group, with no dead links", () => {
    const routes = Object.keys(createAppRouter().routesByPath);
    const targets = [...ALL_NAV_ITEMS, ...CHILD_PAGES].map((entry) => entry.target.to);
    for (const target of targets) expect(routes).toContain(target);

    expect(NAV_GROUPS.map((group) => [group.label, group.items.map((item) => item.label)])).toEqual([
      ["You", ["Home", "Sessions", "Trends", "Evolve"]],
      ["Harness", ["Harness"]],
    ]);
    expect(SYSTEM_ITEMS.map((item) => item.label)).toEqual(["Settings"]);
  });

  it("leaves no route without a sidebar item or a parent that has one", () => {
    const routes = Object.keys(createAppRouter().routesByPath);
    for (const path of routes) {
      const concrete = path.replace("$sessionId", "abc");
      expect(resolveLocation(concrete).active, path).toBeDefined();
    }
  });

  it("highlights Settings and shows a breadcrumb for its child pages", () => {
    expect(resolveLocation("/changelog")).toMatchObject({
      active: { id: "settings" },
      breadcrumb: [{ label: "Settings" }, { label: "Changelog" }],
    });
    expect(resolveLocation("/application-log").breadcrumb.map((part) => part.label)).toEqual([
      "Settings",
      "Application log",
    ]);
  });

  it("highlights Sessions for a session detail page", () => {
    expect(resolveLocation("/sessions/abc")).toMatchObject({
      active: { id: "sessions" },
      breadcrumb: [{ label: "Sessions" }, { label: "Session" }],
    });
  });

  it("lists a help row for every go-to shortcut, and none for a page that does not exist", () => {
    const goRows = SHORTCUT_ROWS.filter((row) => row.keys[0] === "G").map((row) => row.keys[1]);
    const goKeys = ALL_NAV_ITEMS.flatMap((item) => (item.goKey ? [item.goKey.toUpperCase()] : []));
    expect(goRows.sort()).toEqual(goKeys.sort());
  });
});
