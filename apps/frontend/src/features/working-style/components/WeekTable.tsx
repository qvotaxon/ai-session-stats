import { FiguresTable } from "../../trends/components/FiguresTable";
import type { CardModel, TableRowModel } from "../../trends/figures";
import { formatTooLittleData, type InProgress, type Row, type SeriesState } from "../comparison";
import { formatSample, formatWithUnit } from "../format";
import { formatWeekOf, formatWeekSpan } from "../weeks";

/** A week with a figure fills both columns; a week below its minimum says what is missing across them. */
const tableRow = (
  key: string,
  week: string,
  data: Row | InProgress,
  unit: string,
  sampleUnit: string,
): TableRowModel =>
  data.kind === "value"
    ? { key, week, note: null, cells: [formatWithUnit(data.value, unit), formatSample(data.sample, sampleUnit)] }
    : { key, week, note: formatTooLittleData(data), cells: [] };

/**
 * What the chart shows, behind "Figures per week": every complete week of the range with its value and its sample, or
 * what is missing, the median where it is drawn, and the week in progress as its own row.
 */
export const WeekTable = ({
  caption,
  unit,
  sampleUnit,
  state,
  today,
}: {
  caption: string;
  unit: string;
  sampleUnit: string;
  state: SeriesState;
  today: Date;
}) => {
  const table: CardModel["table"] = {
    columns: ["Figure", "Sample"],
    rows: state.rows.map((row) => tableRow(row.weekId, formatWeekOf(row.weekId), row, unit, sampleUnit)),
  };
  if (state.chart.median !== null && state.compared.kind === "comparison") {
    table.rows.push({
      key: "median",
      week: `Your median of ${state.compared.basis.earlierWeeks} earlier weeks`,
      note: formatWithUnit(state.chart.median, unit),
      cells: [],
    });
  }
  if (state.inProgress) {
    const week = `This week so far, ${formatWeekSpan(state.inProgress.weekId, today)}`;
    table.rows.push(tableRow("in-progress", week, state.inProgress, unit, sampleUnit));
  }

  if (table.rows.length === 0) return null;

  return (
    <div data-slot="week-table">
      <FiguresTable caption={caption} table={table} />
    </div>
  );
};
