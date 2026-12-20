import { Table, TableBody, TableCaption, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { formatTooLittleData, type SeriesState } from "../comparison";
import { formatSample, formatWithUnit } from "../format";
import { formatWeekOf, formatWeekSpan } from "../weeks";

/**
 * What the chart shows, as a table for assistive technology: every complete week of the range with its value and its
 * sample, or what is missing, the median where it is drawn, and the week in progress as its own row.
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
}) => (
  <Table className="sr-only" data-slot="week-table">
    <TableCaption>{caption}</TableCaption>
    <TableHeader>
      <TableRow>
        <TableHead>Week</TableHead>
        <TableHead>Figure</TableHead>
        <TableHead>Sample</TableHead>
      </TableRow>
    </TableHeader>
    <TableBody>
      {state.rows.map((row) => (
        <TableRow key={row.weekId}>
          <TableCell>{formatWeekOf(row.weekId)}</TableCell>
          {row.kind === "value" ? (
            <>
              <TableCell>{formatWithUnit(row.value, unit)}</TableCell>
              <TableCell>{formatSample(row.sample, sampleUnit)}</TableCell>
            </>
          ) : (
            <TableCell colSpan={2}>{formatTooLittleData(row)}</TableCell>
          )}
        </TableRow>
      ))}
      {state.chart.median !== null && state.compared.kind === "comparison" && (
        <TableRow>
          <TableCell>{`Your median of ${state.compared.basis.earlierWeeks} earlier weeks`}</TableCell>
          <TableCell colSpan={2}>{formatWithUnit(state.chart.median, unit)}</TableCell>
        </TableRow>
      )}
      {state.inProgress && (
        <TableRow>
          <TableCell>{`This week so far, ${formatWeekSpan(state.inProgress.weekId, today)}`}</TableCell>
          {state.inProgress.kind === "value" ? (
            <>
              <TableCell>{formatWithUnit(state.inProgress.value, unit)}</TableCell>
              <TableCell>{formatSample(state.inProgress.sample, sampleUnit)}</TableCell>
            </>
          ) : (
            <TableCell colSpan={2}>{formatTooLittleData(state.inProgress)}</TableCell>
          )}
        </TableRow>
      )}
    </TableBody>
  </Table>
);
