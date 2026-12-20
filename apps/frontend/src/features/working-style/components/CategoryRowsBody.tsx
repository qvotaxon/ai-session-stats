import { Hourglass } from "lucide-react";
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "@/components/ui/collapsible";
import { MIN_RUNS_FOR_RATE, type SingleWeekState } from "../comparison";
import { formatSample } from "../format";
import { formatPercent } from "@/lib/format";
import { formatWeekOf } from "../weeks";
import { EmptyLine } from "./EmptyLine";

type CategoryWeek = Extract<SingleWeekState, { categories: unknown }>;

/**
 * The build and test card: a row per command category with 100 runs or more in the last complete week (rate and
 * runs), and the other categories as counts only, in a section that is closed by default. No chart, comparison,
 * median or week in progress.
 */
export const CategoryRowsBody = ({ state }: { state: CategoryWeek }) => {
  const { top, below } = state.categories;
  return (
    <div className="space-y-2" data-slot="category-rows">
      <p className="text-xs text-muted-foreground">{formatWeekOf(state.weekId)}</p>
      {top.length === 0 ? (
        <EmptyLine
          icon={Hourglass}
          title={`No command category reached ${MIN_RUNS_FOR_RATE} runs in the ${formatWeekOf(state.weekId).replace("Week", "week")}.`}
        />
      ) : (
        <ul className="space-y-1 text-sm">
          {top.map((row) => (
            <li key={row.category} className="flex justify-between gap-2" data-category={row.category}>
              <span>{row.category}</span>
              <span className="tabular-nums">{`${formatPercent(row.rate)}, ${formatSample(row.runs, "runs")}`}</span>
            </li>
          ))}
        </ul>
      )}
      {below.length > 0 && (
        <Collapsible defaultOpen={false}>
          <CollapsibleTrigger>{`Fewer than ${MIN_RUNS_FOR_RATE} runs (${below.length} ${below.length === 1 ? "category" : "categories"})`}</CollapsibleTrigger>
          <CollapsibleContent>
            <ul className="space-y-1 text-xs text-muted-foreground" data-slot="category-counts">
              {below.map((row) => (
                <li key={row.category} className="flex justify-between gap-2">
                  <span>{row.category}</span>
                  <span className="tabular-nums">{`${formatSample(row.runs, "runs")}, ${formatSample(row.failures, "failures")}`}</span>
                </li>
              ))}
            </ul>
          </CollapsibleContent>
        </Collapsible>
      )}
    </div>
  );
};
