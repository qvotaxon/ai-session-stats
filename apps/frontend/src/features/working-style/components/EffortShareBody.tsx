import { Hourglass } from "lucide-react";
import { CompositionBar } from "@/components/ui/composition-bar";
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
      <CompositionBar
        segments={segments.map(({ rating, count }) => ({
          id: rating,
          label: RATINGS[rating].label,
          value: count,
          valueText: `${count} (${formatPercent(count / ratedSessions)})`,
          className: RATINGS[rating].className,
        }))}
      />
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
