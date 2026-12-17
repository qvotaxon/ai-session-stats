import { formatInteger } from "@/lib/format";

export type SectionKey = "features" | "fixes" | "perf" | "deps";

export interface Release {
  version: string;
  sections: Record<SectionKey, string[]>;
  hasUserFacingContent: boolean;
}

export interface Counts {
  moreFeatures: number;
  moreFixes: number;
  deps: number;
}

export interface Summary {
  kind: "none" | "deps-only" | "summary";
  heading: string;
  listed: { features: string[]; fixes: string[] };
  counts: Counts;
}

/** Section names exactly as release-please writes them (release-please-config.json). Reverts and unknown headings are left out on purpose. */
const SECTION_KEYS: Record<string, SectionKey> = {
  Features: "features",
  "Bug Fixes": "fixes",
  "Performance Improvements": "perf",
  Dependencies: "deps",
};

const RELEASE_HEADING = /^##\s+\[?(\d+\.\d+\.\d+)\]?(?:\(|\s|$)/;
const LINK = String.raw`\[[^\]]*\]\([^)]*\)`;
const TRAILING_LINK_GROUP = new RegExp(String.raw`\s*\(${LINK}\)\s*$`);
const TRAILING_CLOSES = new RegExp(String.raw`,\s*closes\s+${LINK}(?:,\s*${LINK})*\s*$`);
const SCOPE = /^\*\*[^*]+:\*\*\s*/;
const ANY_LINK = /\[([^\]]*)\]\([^)]*\)/g;

const cleanItem = (raw: string): string => {
  let text = raw;
  for (;;) {
    const next = text.replace(TRAILING_CLOSES, "").replace(TRAILING_LINK_GROUP, "");
    if (next === text) break;
    text = next;
  }
  text = text.replace(SCOPE, "").replace(ANY_LINK, "$1").replace(/\*\*/g, "").trim();
  return text.charAt(0).toUpperCase() + text.slice(1);
};

/** Reads CHANGELOG.md as release-please writes it, newest release first. Item text is plain text, never markdown. */
export const parseReleases = (markdown: string): Release[] => {
  const releases: Release[] = [];
  let current: Release | null = null;
  let section: SectionKey | null = null;

  for (const line of markdown.split(/\r?\n/)) {
    if (line.startsWith("## ")) {
      // Any "## " line ends the release above, also one that is not a version, so items never leak across.
      const match = RELEASE_HEADING.exec(line);
      current = match?.[1]
        ? { version: match[1], sections: { features: [], fixes: [], perf: [], deps: [] }, hasUserFacingContent: false }
        : null;
      section = null;
      if (current) releases.push(current);
    } else if (line.startsWith("### ")) {
      section = SECTION_KEYS[line.slice(4).trim()] ?? null;
    } else if (current && section && line.startsWith("* ")) {
      const item = cleanItem(line.slice(2));
      if (item) {
        current.sections[section].push(item);
        current.hasUserFacingContent = true;
      }
    }
  }
  return releases;
};

export const LIMITS = { features: 3, total: 4 } as const;

/**
 * What to do when the stored version is newer than the installed one (a downgrade, by changelog order).
 * Default, not yet confirmed by the owner (#480, question 11): show nothing; the caller stores the installed version.
 */
export type DowngradeBehaviour = "store-silently" | "show-current";
export const ON_DOWNGRADE: DowngradeBehaviour = "store-silently";

const NONE = (heading: string): Summary => ({
  kind: "none",
  heading,
  listed: { features: [], fixes: [] },
  counts: { moreFeatures: 0, moreFixes: 0, deps: 0 },
});

/**
 * Summarises what is new since `lastSeen`, walking the changelog by its own order (no version comparison).
 * `releases` is newest first. "none" means there is nothing to show.
 */
export const summarise = (
  releases: Release[],
  current: string,
  lastSeen: string,
  limits: typeof LIMITS = LIMITS,
  onDowngrade: DowngradeBehaviour = ON_DOWNGRADE,
): Summary => {
  const currentIndex = releases.findIndex((r) => r.version === current);
  if (currentIndex < 0) return NONE("New in this version");
  const seenIndex = releases.findIndex((r) => r.version === lastSeen);

  let picked: Release[];
  if (seenIndex === currentIndex) return NONE("New in this version");
  // Every release has an entry, so a stored version that is not in this changelog is newer than this build: a downgrade.
  else if (seenIndex < currentIndex) {
    // Includes -1, a stored version that is not in the changelog at all.
    if (onDowngrade === "store-silently") return NONE("New in this version");
    picked = [releases[currentIndex]!];
  } else picked = releases.slice(currentIndex, seenIndex);

  const heading = picked.length > 1 ? `New since v${lastSeen}` : "New in this version";
  const features = picked.flatMap((r) => r.sections.features);
  const fixes = [...picked.flatMap((r) => r.sections.fixes), ...picked.flatMap((r) => r.sections.perf)];
  const deps = picked.reduce((sum, r) => sum + r.sections.deps.length, 0);

  const listedFeatures = features.slice(0, limits.features);
  const listedFixes = fixes.slice(0, Math.max(0, limits.total - listedFeatures.length));
  const counts = {
    moreFeatures: features.length - listedFeatures.length,
    moreFixes: fixes.length - listedFixes.length,
    deps,
  };

  const kind = features.length + fixes.length > 0 ? "summary" : deps > 0 ? "deps-only" : "none";
  return { kind, heading, listed: { features: listedFeatures, fixes: listedFixes }, counts };
};

const part = (count: number, one: string, many: string): string | null =>
  count === 0 ? null : `${formatInteger(count)} ${count === 1 ? one : many}`;

/** "And 2 more features, 5 more fixes and 3 dependency updates."; null when every count is zero. */
export const countsLine = (counts: Counts): string | null => {
  const parts = [
    part(counts.moreFeatures, "more feature", "more features"),
    part(counts.moreFixes, "more fix", "more fixes"),
    part(counts.deps, "dependency update", "dependency updates"),
  ].filter((p): p is string => p !== null);
  if (parts.length === 0) return null;
  const last = parts.pop();
  return `And ${parts.length > 0 ? `${parts.join(", ")} and ${last}` : last}.`;
};
