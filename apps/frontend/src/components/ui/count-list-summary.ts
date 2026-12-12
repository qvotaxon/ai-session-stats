import { formatInteger } from "@/lib/format";
import type { CountListItem } from "./count-list";

/** The screen-reader summary of a count list, for example "Main agent 31, Subagents 19". */
export const countListSummary = (items: readonly CountListItem[]): string =>
  items.map((item) => `${item.name} ${formatInteger(item.count ?? 0)}`).join(", ");
