import { ArrowDown, ArrowUp, CalendarOff, Hourglass, Minus } from "lucide-react";
import { formatTooLittleData, type Compared, type SeriesState } from "../comparison";
import { formatSample, formatSigned, formatWithUnit } from "../format";
import type { MetricEntry } from "../metrics";
import { formatWeekOf } from "../weeks";
import { EmptyLine } from "./EmptyLine";
import { InProgressLine } from "./InProgressLine";
import { SeriesChart } from "./SeriesChart";
import { WeekTable } from "./WeekTable";

const ARROWS = { up: ArrowUp, down: ArrowDown, flat: Minus } as const;

const ComparedLine = ({ compared, metric }: { compared: Compared; metric: MetricEntry }) => {
  switch (compared.kind) {
    case "notAvailable":
      return <EmptyLine icon={CalendarOff} title="No complete week yet." />;
    case "tooLittleData":
      return (
        <EmptyLine icon={Hourglass} title={formatWeekOf(compared.weekId)} fact={`${formatTooLittleData(compared)}`} />
      );
    case "value":
      return (
        <div className="space-y-0.5" data-slot="compared">
          <p className="text-xl font-semibold tabular-nums">{formatWithUnit(compared.value, compared.unit)}</p>
          <p className="text-xs text-muted-foreground">
            {`${formatWeekOf(compared.weekId)}, ${formatSample(compared.sample, metric.sampleUnit)}`}
          </p>
          {compared.noComparison && (
            <p className="text-xs text-muted-foreground" data-slot="no-comparison">
              {`No comparison: ${formatTooLittleData({ ...compared.noComparison, sampleUnit: "earlier weeks with data" })}.`}
            </p>
          )}
        </div>
      );
    case "comparison": {
      const Arrow = ARROWS[compared.arrow];
      return (
        <div className="space-y-0.5" data-slot="compared">
          <p className="text-xl font-semibold tabular-nums">{formatWithUnit(compared.value, compared.unit)}</p>
          <p className="flex items-center gap-1 text-xs text-muted-foreground" data-slot="difference">
            <Arrow aria-hidden="true" className="size-3.5 shrink-0" />
            <span>
              {`${formatSigned(compared.difference, compared.unit)} vs your median of ${compared.basis.earlierWeeks} earlier weeks (${formatWithUnit(compared.median, compared.unit)})`}
            </span>
          </p>
          <p className="text-xs text-muted-foreground">
            {`${formatWeekOf(compared.weekId)}, ${formatSample(compared.sample, metric.sampleUnit)}`}
          </p>
        </div>
      );
    }
  }
};

/** The body of a card of kind `series`: the compared week, the chart, "This week so far" and the table. */
export const SeriesBody = ({ metric, state, today }: { metric: MetricEntry; state: SeriesState; today: Date }) => (
  <div className="space-y-2">
    <ComparedLine compared={state.compared} metric={metric} />
    {state.chart.points.some((point) => point.value !== null) && <SeriesChart chart={state.chart} unit={metric.unit} />}
    {state.inProgress && (
      <InProgressLine
        state={state.inProgress}
        sampleUnit={metric.sampleUnit}
        today={today}
        compares={metric.comparison}
      />
    )}
    <WeekTable
      caption={`${metric.title}, by week`}
      unit={metric.unit}
      sampleUnit={metric.sampleUnit}
      state={state}
      today={today}
    />
  </div>
);
