import { Activity, Database, Hash, Wrench } from "lucide-react";
import { QueryErrorAlert } from "@/common/QueryErrorAlert";
import { PageHeader } from "@/components/layout/PageHeader";
import { Card, CardAction, CardContent, CardHeader } from "@/components/ui/card";
import { KpiTile } from "@/components/ui/kpi-tile";
import { Skeleton } from "@/components/ui/skeleton";
import { ClaudeAllowanceCard } from "@/features/overview/ClaudeAllowanceCard";
import { PluginUpdateBanner } from "@/features/overview/PluginUpdateBanner";
import { RecentSessionsCard } from "@/features/overview/RecentSessionsCard";
import { useOverview } from "@/features/overview/api";
import {
  failurePercent,
  hasEnoughSample,
  MIN_SAMPLE,
  TOOL_FAILURE_WARNING_FROM_PERCENT,
  toolFailureLevel,
} from "@/features/overview/metricThresholds";
import { ThresholdBadge } from "@/features/overview/ThresholdBadge";
import { formatCompact, formatDateTime, formatInteger } from "@/lib/format";

const toolFailureContext = (failures: number, calls: number) =>
  hasEnoughSample(calls)
    ? `${failurePercent(failures, calls)}% of ${formatInteger(calls)} tool calls, all history`
    : `of ${formatInteger(calls)} tool calls, all history. Too little data for a rate: it needs ${MIN_SAMPLE} calls`;

const KpiSkeleton = () => (
  <div role="status" aria-label="Loading key figures" className="grid grid-cols-2 gap-3 lg:grid-cols-4">
    {[0, 1, 2, 3].map((tile) => (
      <div key={tile} className="space-y-2 rounded-lg border bg-card px-3 py-2.5">
        <Skeleton className="h-3 w-2/3" />
        <Skeleton className="h-[26px] w-1/3" />
        <Skeleton className="h-3 w-3/4" />
      </div>
    ))}
  </div>
);

const SessionsSkeleton = () => (
  <Card role="status" aria-label="Loading recent sessions">
    <CardHeader>
      <Skeleton className="h-[13px] w-44" />
      <div className="flex h-4 items-center">
        <Skeleton className="h-3 w-80 max-w-full" />
      </div>
      <CardAction>
        <Skeleton className="h-6 w-24" />
      </CardAction>
    </CardHeader>
    <CardContent className="px-0">
      <div className="border-t">
        {[0, 1, 2].map((row) => (
          <div key={row} className="flex min-h-(--row-height) items-center gap-2 border-b px-3 last:border-b-0">
            <Skeleton className="h-[18px] w-14" />
            <Skeleton className="h-3.5 w-48" />
            <Skeleton className="ml-auto h-3 w-64" />
          </div>
        ))}
      </div>
    </CardContent>
  </Card>
);

const DashboardPage = () => {
  const query = useOverview();
  return (
    <div className="space-y-3">
      <PageHeader
        title="Home"
        description="What needs your attention now, and your recent work. Analysis stays on this machine."
      />
      <PluginUpdateBanner />
      {query.isPending ? (
        <KpiSkeleton />
      ) : query.data ? (
        <dl className="grid grid-cols-2 gap-3 lg:grid-cols-4">
          <KpiTile
            label="Sessions active"
            icon={<Activity aria-hidden />}
            value={query.data.recentlyActiveSessions}
            format={formatInteger}
            context={`last 7 days, vs ${formatInteger(query.data.previousWeekActiveSessions)} in the 7 days before (lower bound)`}
          />
          <KpiTile
            label="Sessions indexed"
            icon={<Database aria-hidden />}
            value={query.data.totalSessions}
            format={formatInteger}
            context="all indexed history"
          />
          <KpiTile
            label="Tokens recorded"
            icon={<Hash aria-hidden />}
            value={query.data.totalTokens}
            format={formatCompact}
            context="all indexed history, not a balance"
          />
          <KpiTile
            label="Tool failures"
            icon={<Wrench aria-hidden />}
            value={query.data.toolFailures}
            format={formatInteger}
            context={toolFailureContext(query.data.toolFailures, query.data.toolCalls)}
            status={
              toolFailureLevel(query.data.toolFailures, query.data.toolCalls) === "warning" && (
                <ThresholdBadge level="warning" label={`Warning: ${TOOL_FAILURE_WARNING_FROM_PERCENT}% or more`} />
              )
            }
          />
        </dl>
      ) : null}
      <div className="grid items-start gap-3 lg:grid-cols-3">
        <div className="lg:col-span-2">
          {query.isPending ? (
            <SessionsSkeleton />
          ) : query.isError ? (
            <QueryErrorAlert title="Could not load Home" error={query.error} onRetry={() => void query.refetch()} />
          ) : (
            <RecentSessionsCard sessions={query.data.recentSessions} />
          )}
        </div>
        <ClaudeAllowanceCard />
      </div>
      {query.data && (
        <p className="text-xs text-muted-foreground">
          Snapshot {formatDateTime(query.data.generatedAt)}. Totals cover all indexed history, not just recent sessions.
          Version evidence and the hook totals are on the MSDC harness page.
        </p>
      )}
    </div>
  );
};

export default DashboardPage;
