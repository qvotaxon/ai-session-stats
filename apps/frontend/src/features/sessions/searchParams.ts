import { z } from "zod";
import { sortFieldSchema } from "./schemas";

export const PAGE_SIZES = [10, 25, 50, 100] as const;

/**
 * URL state of the master list. Invalid or missing values fall back to defaults so a hand-edited URL never breaks
 * the page. Every key is optional on the way in (`default`), so a link to the detail route, a child of the list
 * route, needs no search.
 */
export const sessionsSearchSchema = z.object({
  page: z.number().int().min(1).catch(1).default(1),
  pageSize: z
    .number()
    .refine((value) => (PAGE_SIZES as readonly number[]).includes(value))
    .catch(25)
    .default(25),
  source: z.enum(["all", "copilot", "claude"]).catch("all").default("all"),
  // Which search of this tab belongs to the history entry (searchTexts.ts). The text itself is never in the address.
  searchKey: z.string().optional().catch(undefined),
  // Only in an address of 1.13.0 and older: the route reads the text once and takes it out.
  // TanStack Router JSON-parses search values, so "123" arrives as a number.
  search: z.union([z.string(), z.number()]).transform(String).optional().catch(undefined),
  sort: sortFieldSchema.catch("lastActivityAt").default("lastActivityAt"),
  direction: z.enum(["asc", "desc"]).catch("desc").default("desc"),
});

export type SessionsSearch = z.infer<typeof sessionsSearchSchema>;

export const DEFAULT_SESSIONS_SEARCH: SessionsSearch = {
  page: 1,
  pageSize: 25,
  source: "all",
  sort: "lastActivityAt",
  direction: "desc",
};
