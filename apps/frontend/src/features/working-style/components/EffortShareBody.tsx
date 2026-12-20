import { Hourglass } from "lucide-react";
import { formatPercent } from "@/lib/format";
import { formatTooLittleData, type Rating, type SingleWeekState } from "../comparison";
import { formatWeekOf } from "../weeks";
import { EmptyLine } from "./EmptyLine";

const RATINGS: Record<Rating, { label: string; className: string }> = {
  smooth: { label: "Smooth", className: "bg-chart-1" },
  someFriction: { label: "Some friction", className: "bg-chart-2" },
  hardGoing: { label: "Hard going", className: "bg-chart-3" },
};

type ShareWeek = Extract<SingleWeekState, { share: unknown }>;

/**
 * The effort rating share of the last complete week: three segments in the neutral chart colours, labelled with the
 * rating words, with "n of m sessions rated". Below 5 rated sessions only the N of 5 fact. No status colour, no
 * comparison and no week in progress.
 */
export const EffortShareBody = ({ state }: { state: ShareWeek }) => {
  const { ratedSessions, sessions, segments } = state.share;
  return (
    <div className="space-y-2" data-slot="effort-share">
      <p className="text-xs text-muted-foreground">{formatWeekOf(state.weekId)}</p>
      <div className="flex h-3 w-full gap-0.5 overflow-hidden rounded-sm" data-slot="effort-share-bar">
        {segments.map(({ rating, count }) => (
          <div
            key={rating}
            data-segment={rating}
            className={RATINGS[rating].className}
            style={{ flexGrow: count, flexBasis: 0 }}
          />
        ))}
      </div>
      <ul className="space-y-1 text-sm">
        {segments.map(({ rating, count }) => (
          <li key={rating} className="flex justify-between gap-2">
            <span>{RATINGS[rating].label}</span>
            <span className="tabular-nums">{`${count} (${formatPercent(count / ratedSessions)})`}</span>
          </li>
        ))}
      </ul>
      <p className="text-xs text-muted-foreground">{`${ratedSessions} of ${sessions} sessions rated`}</p>
    </div>
  );
};

/** Below 5 rated sessions: the fact only, no segments. */
export const EffortShareTooLittle = ({
  weekId,
  have,
  need,
  sampleUnit,
}: { weekId: string } & Parameters<typeof formatTooLittleData>[0]) => (
  <EmptyLine icon={Hourglass} title={formatWeekOf(weekId)} fact={formatTooLittleData({ have, need, sampleUnit })} />
);
