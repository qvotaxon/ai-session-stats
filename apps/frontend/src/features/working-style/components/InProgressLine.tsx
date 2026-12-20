import { formatTooLittleData, type InProgress } from "../comparison";
import { formatSample, formatWithUnit } from "../format";
import { formatWeekSpan } from "../weeks";

/**
 * "This week so far": the week in progress as a line of text under the chart. It is plain text. It has no
 * difference, arrow, median, colour, projection, progress element, percentage or animation, and below its minimum it
 * says "too little data, N of M" through the same formatter as any week.
 */
export const InProgressLine = ({
  state,
  sampleUnit,
  today,
  compares,
}: {
  state: InProgress;
  sampleUnit: string;
  today: Date;
  /** Whether the card compares at all. Only then does the line say the week is not compared. */
  compares: boolean;
}) => (
  <p className="text-xs text-muted-foreground" data-slot="in-progress">
    <span className="font-semibold text-subtle-foreground">{`This week so far, ${formatWeekSpan(state.weekId, today)}: `}</span>
    {state.kind === "value"
      ? `${formatWithUnit(state.value, state.unit)}, ${formatSample(state.sample, sampleUnit)}.`
      : formatTooLittleData(state)}
    {state.kind === "value" && compares && (
      <span data-slot="not-compared"> Not compared: the week is not complete.</span>
    )}
  </p>
);
