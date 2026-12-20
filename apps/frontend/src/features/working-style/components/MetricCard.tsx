import { Activity, CalendarOff, Info } from "lucide-react";
import { Card, CardAction, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";
import { InfoDialog } from "@/components/ui/info-dialog";
import type { MetricInfo } from "@/components/ui/metric-info";
import { Skeleton } from "@/components/ui/skeleton";
import { QueryErrorAlert } from "@/common/QueryErrorAlert";
import type { SeriesState, SingleWeekState } from "../comparison";
import type { MetricEntry } from "../metrics";
import { CategoryRowsBody } from "./CategoryRowsBody";
import { EffortShareBody, EffortShareTooLittle } from "./EffortShareBody";
import { EmptyLine } from "./EmptyLine";
import { SeriesBody } from "./SeriesBody";

/** What a card shows. The page builds it from the API with `buildSeriesState` or `singleWeekState`. */
export type CardView =
  | { status: "loading" }
  | { status: "error"; error: Error; onRetry?: () => void }
  | { status: "series"; state: SeriesState }
  | { status: "single"; state: SingleWeekState };

/** The description line under a title, for the two cards whose figure needs one. Draft copy; the page PR settles it. */
const DESCRIPTIONS: Partial<Record<string, string>> = {
  "permission-waits": "Setup figure: follows your permission rules, not the task",
  "parallel-tasks": "Most other sessions active at the same time, per session, as a median over the week",
};

const WITHOUT_TASK_TYPE = {
  permissionSetup: "Not available for one task type: this figure follows the permission setup.",
  severalSessions: "Not available for one task type: this figure spans several sessions at once.",
} as const;

const SingleWeekBody = ({ state }: { state: SingleWeekState }) => {
  if (state.kind === "notAvailable") {
    return (
      <EmptyLine
        icon={CalendarOff}
        title={state.reason === "noCompleteWeek" ? "No complete week yet." : "Not available for this week."}
      />
    );
  }
  if (state.kind === "tooLittleData") return <EffortShareTooLittle {...state} />;
  return "share" in state ? <EffortShareBody state={state} /> : <CategoryRowsBody state={state} />;
};

/**
 * One card of the Working style page: title, info button, and the body for the metric's kind. The comparison is a
 * signed difference with its basis and sample, and no element of a card carries a status colour or a badge.
 */
export const MetricCard = ({
  metric,
  view,
  info,
  today,
  taskTypeFilterSet = false,
}: {
  metric: MetricEntry;
  view: CardView;
  info: MetricInfo;
  /** Today's local date, for the dates of "This week so far". */
  today: Date;
  taskTypeFilterSet?: boolean;
}) => {
  const description = DESCRIPTIONS[metric.id];
  const withoutTaskType = taskTypeFilterSet ? metric.withoutTaskType : null;

  return (
    <Card data-slot="metric-card" data-metric-id={metric.id}>
      <CardHeader>
        <CardTitle>{metric.title}</CardTitle>
        {description && <CardDescription>{description}</CardDescription>}
        <CardAction>
          <InfoDialog label={metric.title} info={info} icon={Activity} />
        </CardAction>
      </CardHeader>
      <CardContent>
        {withoutTaskType !== null ? (
          <EmptyLine icon={Info} title={WITHOUT_TASK_TYPE[withoutTaskType]} />
        ) : view.status === "loading" ? (
          <Skeleton className="h-32 w-full" data-slot="metric-card-skeleton" />
        ) : view.status === "error" ? (
          <QueryErrorAlert title={`${metric.title} could not load`} error={view.error} onRetry={view.onRetry} />
        ) : view.status === "series" ? (
          <SeriesBody metric={metric} state={view.state} today={today} />
        ) : (
          <SingleWeekBody state={view.state} />
        )}
      </CardContent>
    </Card>
  );
};
