import { describe, expect, it } from "vitest";
import manifest from "../../../../../.release-please-manifest.json";
import changelog from "../../../../../CHANGELOG.md?raw";
import { ON_DOWNGRADE, countsLine, parseReleases, summarise, type Release } from "./parseChangelog";

const LINK = (n: number) => `([#${n}](https://example.test/pull/${n}))`;
const SHA = (s: string) => `([${s}](https://example.test/commit/${s}))`;
const HEAD = (v: string) => `## [${v}](https://example.test/compare/v0...v${v}) (2026-01-01)`;

// Shapes copied from CHANGELOG.md, with made-up text.
const FIXTURE = [
  "# Changelog",
  "",
  HEAD("1.9.0"),
  "",
  "### Features",
  "",
  `* **frontend:** add a thing to the dashboard ${LINK(11)} ${SHA("aaaaaaa")}`,
  `* show a second thing ${LINK(12)} ${SHA("bbbbbbb")}`,
  "",
  "### Bug Fixes",
  "",
  `* **api:** repair the broken thing ${LINK(13)} ${SHA("ccccccc")}`,
  "",
  HEAD("1.8.4"),
  "",
  "### Dependencies",
  "",
  `* bump a-package from 1 to 2 ${LINK(14)} ${SHA("ddddddd")}`,
  `* bump b-package from 3 to 4 ${LINK(15)} ${SHA("eeeeeee")}`,
  "",
  HEAD("1.8.3"),
  "",
  "",
  "No user-facing changes.",
  "",
  HEAD("1.8.2"),
  "",
  "### Features",
  "",
  `* older feature ${LINK(16)} ${SHA("fffffff")}`,
  "",
  "## 1.0.0 (2026-01-01)",
  "",
  "### Features",
  "",
  `* first release feature ${SHA("1111111")}`,
  "",
].join("\n");

const byVersion = (releases: Release[], version: string): Release => {
  const found = releases.find((r) => r.version === version);
  if (!found) throw new Error(`no release ${version}`);
  return found;
};

describe("parseReleases", () => {
  const releases = parseReleases(FIXTURE);

  it("reads releases newest first, bracketed and unbracketed headings", () => {
    expect(releases.map((r) => r.version)).toEqual(["1.9.0", "1.8.4", "1.8.3", "1.8.2", "1.0.0"]);
  });

  it("strips links, the sha, the scope, and capitalises", () => {
    expect(byVersion(releases, "1.9.0").sections.features).toEqual([
      "Add a thing to the dashboard",
      "Show a second thing",
    ]);
    expect(byVersion(releases, "1.9.0").sections.fixes).toEqual(["Repair the broken thing"]);
  });

  it("keeps dependencies as items, in their own section", () => {
    const r = byVersion(releases, "1.8.4");
    expect(r.sections.deps).toHaveLength(2);
    expect(r.sections.features).toEqual([]);
    expect(r.hasUserFacingContent).toBe(true);
  });

  it("gives a release with only 'No user-facing changes.' no content", () => {
    const r = byVersion(releases, "1.8.3");
    expect(r.hasUserFacingContent).toBe(false);
    expect(Object.values(r.sections).flat()).toEqual([]);
  });

  it("keeps an item with only a sha link and the unbracketed 1.0.0 item inside 1.0.0", () => {
    expect(byVersion(releases, "1.0.0").sections.features).toEqual(["First release feature"]);
    expect(byVersion(releases, "1.8.2").sections.features).toEqual(["Older feature"]);
  });

  it("removes a trailing 'closes' clause, with one or several issues", () => {
    const md = [
      HEAD("2.0.0"),
      "### Bug Fixes",
      `* one issue ${SHA("abc1234")}, closes [#1](https://example.test/issues/1)`,
      `* two issues ${LINK(2)} ${SHA("abc1235")}, closes [#3](https://example.test/issues/3), [#4](https://example.test/issues/4)`,
    ].join("\n");
    expect(parseReleases(md)[0]?.sections.fixes).toEqual(["One issue", "Two issues"]);
  });

  it("turns remaining links into their text and drops bold markers", () => {
    const md = [
      HEAD("2.0.0"),
      "### Features",
      `* use [the thing](https://example.test/x) with **care** ${LINK(5)}`,
    ].join("\n");
    expect(parseReleases(md)[0]?.sections.features).toEqual(["Use the thing with care"]);
  });

  it("lists performance improvements and ignores reverts and unknown headings", () => {
    const md = [
      HEAD("2.0.0"),
      "### Performance Improvements",
      `* faster start ${LINK(6)}`,
      "### Reverts",
      `* revert something ${LINK(7)}`,
      "### ⚠ BREAKING CHANGES",
      "* a breaking thing",
      "### Miscellaneous",
      "* a misc thing",
    ].join("\n");
    const r = parseReleases(md)[0]!;
    expect(r.sections.perf).toEqual(["Faster start"]);
    expect(Object.values(r.sections).flat()).toEqual(["Faster start"]);
  });

  it("gives a reverts-only release no user-facing content", () => {
    const md = [HEAD("2.0.0"), "### Reverts", `* revert something ${LINK(7)}`].join("\n");
    expect(parseReleases(md)[0]?.hasUserFacingContent).toBe(false);
  });

  it("ends a release at any '## ' line, also one that is not a version", () => {
    const md = [
      HEAD("2.0.1"),
      "### Features",
      `* belongs to 2.0.1 ${LINK(1)}`,
      "## Unreleased notes",
      `* must not leak into any release ${LINK(2)}`,
      HEAD("2.0.0"),
      "### Features",
      `* belongs to 2.0.0 ${LINK(3)}`,
    ].join("\n");
    const releases = parseReleases(md);
    expect(releases.map((r) => r.version)).toEqual(["2.0.1", "2.0.0"]);
    expect(releases[0]?.sections.features).toEqual(["Belongs to 2.0.1"]);
    expect(releases[1]?.sections.features).toEqual(["Belongs to 2.0.0"]);
  });

  it("reads CRLF files", () => {
    const releases = parseReleases(FIXTURE.replace(/\n/g, "\r\n"));
    expect(byVersion(releases, "1.9.0").sections.features).toEqual([
      "Add a thing to the dashboard",
      "Show a second thing",
    ]);
  });
});

describe("the bundled CHANGELOG.md", () => {
  const releases = parseReleases(changelog);

  it("parses one release per '## ' line", () => {
    expect(releases.length).toBe((changelog.match(/^## /gm) ?? []).length);
  });

  it("has the manifest version as its newest release", () => {
    expect(releases[0]?.version).toBe(manifest["."]);
  });

  it("has an entry for every release: each compare link starts at the version of the next entry", () => {
    // This is why a stored version missing from the bundled changelog can only be newer than the build.
    const headings = changelog.split(/\r?\n/).filter((line) => line.startsWith("## "));
    expect(headings.length).toBeGreaterThan(1);
    headings.slice(0, -1).forEach((heading, index) => {
      const match = /compare\/v(\d+\.\d+\.\d+)\.\.\.v(\d+\.\d+\.\d+)/.exec(heading);
      expect(match, heading).not.toBeNull();
      expect(match?.[2]).toBe(releases[index]?.version);
      expect(match?.[1]).toBe(releases[index + 1]?.version);
    });
  });

  it("leaves no link, bold marker or closes clause in any item", () => {
    const items = releases.flatMap((r) => Object.values(r.sections).flat());
    expect(items.length).toBeGreaterThan(0);
    for (const item of items) {
      expect(item).not.toContain("closes");
      expect(item).not.toContain("](");
      expect(item).not.toContain("**");
    }
  });
});

const release = (version: string, sections: Partial<Release["sections"]>): Release => {
  const full = { features: [], fixes: [], perf: [], deps: [], ...sections };
  return { version, sections: full, hasUserFacingContent: Object.values(full).some((s) => s.length > 0) };
};

const LOG = [
  release("1.9.0", { features: ["F1", "F2"], fixes: ["X1"] }),
  release("1.8.4", { deps: ["D1", "D2"] }),
  release("1.8.3", {}),
  release("1.8.2", { fixes: ["X2"] }),
];

describe("summarise", () => {
  it("summarises the current release alone", () => {
    const s = summarise(LOG, "1.9.0", "1.8.4");
    expect(s.kind).toBe("summary");
    expect(s.heading).toBe("New in this version");
    expect(s.listed).toEqual({ features: ["F1", "F2"], fixes: ["X1"] });
    expect(s.counts).toEqual({ moreFeatures: 0, moreFixes: 0, deps: 0 });
  });

  it("combines skipped releases under 'New since v{x}'", () => {
    const s = summarise(LOG, "1.9.0", "1.8.2");
    expect(s.heading).toBe("New since v1.8.2");
    expect(s.kind).toBe("summary");
    expect(s.listed.features).toEqual(["F1", "F2"]);
    expect(s.counts.deps).toBe(2);
  });

  // Changed from "shows the current release when the stored entry is not found": that encoded the wrong behaviour.
  // Every release has an entry (see the real-file test), so a stored version missing here is newer than this build.
  it("treats a stored version that is not in the changelog as a downgrade: shows nothing", () => {
    expect(summarise(LOG, "1.9.0", "7.7.7").kind).toBe("none");
  });

  it("can show the current release when the stored version is not in the changelog", () => {
    const s = summarise(LOG, "1.9.0", "7.7.7", undefined, "show-current");
    expect(s.heading).toBe("New in this version");
    expect(s.listed.features).toEqual(["F1", "F2"]);
  });

  it("gives none when the current version is not in the changelog", () => {
    expect(summarise(LOG, "9.9.9", "1.8.2").kind).toBe("none");
  });

  it("gives none when nothing is new", () => {
    expect(summarise(LOG, "1.9.0", "1.9.0").kind).toBe("none");
  });

  it("uses the downgrade default: show nothing", () => {
    expect(ON_DOWNGRADE).toBe("store-silently");
    expect(summarise(LOG, "1.8.4", "1.9.0").kind).toBe("none");
  });

  it("can show the current release on a downgrade", () => {
    const s = summarise(LOG, "1.8.4", "1.9.0", undefined, "show-current");
    expect(s.kind).toBe("deps-only");
    expect(s.heading).toBe("New in this version");
  });

  it("gives deps-only for a dependency-only release", () => {
    const s = summarise(LOG, "1.8.4", "1.8.3");
    expect(s.kind).toBe("deps-only");
    expect(s.counts.deps).toBe(2);
    expect(s.listed).toEqual({ features: [], fixes: [] });
  });

  it("gives none for a release without sections", () => {
    expect(summarise(LOG, "1.8.3", "1.8.2").kind).toBe("none");
  });

  it("gives none for a reverts-only release", () => {
    const log = [parseReleases([HEAD("2.0.0"), "### Reverts", `* r ${LINK(1)}`].join("\n"))[0]!, release("1.9.0", {})];
    expect(summarise(log, "2.0.0", "1.9.0").kind).toBe("none");
  });

  it("lists 3 features and 1 fix and counts the rest", () => {
    const log = [
      release("2.0.0", {
        features: ["a", "b", "c", "d", "e"],
        fixes: ["f1", "f2", "f3", "f4", "f5", "f6"],
      }),
      release("1.9.0", {}),
    ];
    const s = summarise(log, "2.0.0", "1.9.0");
    expect(s.listed).toEqual({ features: ["a", "b", "c"], fixes: ["f1"] });
    expect(s.counts).toEqual({ moreFeatures: 2, moreFixes: 5, deps: 0 });
  });

  it("starts with fixes when there are no features, up to 4 items", () => {
    const log = [release("2.0.0", { fixes: ["f1", "f2", "f3", "f4", "f5"] }), release("1.9.0", {})];
    const s = summarise(log, "2.0.0", "1.9.0");
    expect(s.listed).toEqual({ features: [], fixes: ["f1", "f2", "f3", "f4"] });
    expect(s.counts.moreFixes).toBe(1);
  });

  it("lists and counts performance improvements with the fixes, after the fixes", () => {
    const log = [release("2.0.0", { fixes: ["f1"], perf: ["p1", "p2", "p3", "p4"] }), release("1.9.0", {})];
    const s = summarise(log, "2.0.0", "1.9.0");
    expect(s.listed.fixes).toEqual(["f1", "p1", "p2", "p3"]);
    expect(s.counts.moreFixes).toBe(1);
  });
});

describe("countsLine", () => {
  it("is null when every count is zero", () => {
    expect(countsLine({ moreFeatures: 0, moreFixes: 0, deps: 0 })).toBeNull();
  });

  it("uses the singular for one", () => {
    expect(countsLine({ moreFeatures: 1, moreFixes: 0, deps: 0 })).toBe("And 1 more feature.");
    expect(countsLine({ moreFeatures: 0, moreFixes: 1, deps: 0 })).toBe("And 1 more fix.");
    expect(countsLine({ moreFeatures: 0, moreFixes: 0, deps: 1 })).toBe("And 1 dependency update.");
  });

  it("uses the plural otherwise and leaves zero counts out", () => {
    expect(countsLine({ moreFeatures: 0, moreFixes: 2, deps: 3 })).toBe("And 2 more fixes and 3 dependency updates.");
    expect(countsLine({ moreFeatures: 2, moreFixes: 5, deps: 3 })).toBe(
      "And 2 more features, 5 more fixes and 3 dependency updates.",
    );
  });

  it("formats large numbers with a separator", () => {
    expect(countsLine({ moreFeatures: 0, moreFixes: 1200, deps: 0 })).toBe("And 1,200 more fixes.");
  });
});
