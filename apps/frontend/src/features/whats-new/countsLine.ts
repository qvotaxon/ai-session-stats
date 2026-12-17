import { formatInteger } from "@/lib/format";

export interface Counts {
  moreFeatures: number;
  moreFixes: number;
  deps: number;
}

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
