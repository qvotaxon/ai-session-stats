import { z } from "zod";

/**
 * The filters of the Trends page as the URL holds them. The URL holds the range preset and never a date, so no link can
 * ask for a day. Invalid values fall back, as in the sessions search.
 */
export const trendsSearchSchema = z.object({
  source: z.enum(["both", "claude", "copilot"]).catch("both").default("both"),
  project: z
    .string()
    .regex(/^[0-9a-fA-F]{64}$/)
    .optional()
    .catch(undefined),
  range: z.enum(["4w", "12w", "all"]).catch("12w").default("12w"),
});

export type TrendsSearch = z.infer<typeof trendsSearchSchema>;

export const DEFAULT_TRENDS_SEARCH: TrendsSearch = { source: "both", range: "12w" };

const WEEKS = { "4w": 4, "12w": 12 } as const;

const pad = (value: number) => String(value).padStart(2, "0");

/** N complete weeks plus the week in progress: the Monday of this week minus N weeks, on the local date. */
export const rangeFrom = (range: TrendsSearch["range"], today: Date): string | undefined => {
  if (range === "all") return undefined;
  const sinceMonday = (today.getDay() + 6) % 7;
  const monday = new Date(today.getFullYear(), today.getMonth(), today.getDate() - sinceMonday - WEEKS[range] * 7);
  return `${monday.getFullYear()}-${pad(monday.getMonth() + 1)}-${pad(monday.getDate())}`;
};
