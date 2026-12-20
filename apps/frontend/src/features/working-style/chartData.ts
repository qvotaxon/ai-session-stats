import type { SeriesState } from "./comparison";
import { formatWeekStart } from "./weeks";

export type ChartDatum = { weekId: string; label: string; value: number | null; median?: number };

/**
 * The data of the chart: one entry per complete week of the range, ending at the compared week. A week below its
 * minimum keeps `value: null` (a gap, never 0). The median is the same number on every entry and is present only when
 * the card compares. The week in progress is not an entry.
 */
export const toChartData = ({ points, median }: SeriesState["chart"]): ChartDatum[] =>
  points.map((point) => ({
    weekId: point.weekId,
    label: formatWeekStart(point.weekId),
    value: point.value,
    ...(median === null ? {} : { median }),
  }));
