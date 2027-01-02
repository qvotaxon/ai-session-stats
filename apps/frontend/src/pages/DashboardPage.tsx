import { Activity, Database, Hash, Wrench } from "lucide-react";
import { QueryErrorAlert } from "@/common/QueryErrorAlert";
import { PageHeader } from "@/components/layout/PageHeader";
import { Card, CardAction, CardContent, CardHeader } from "@/components/ui/card";
import { InfoDialog } from "@/components/ui/info-dialog";
import { KpiTile, KpiTileSkeleton } from "@/components/ui/kpi-tile";
import { Skeleton } from "@/components/ui/skeleton";
import { ClaudeAllowanceCard } from "@/features/overview/ClaudeAllowanceCard";
import { AppUpdateBanner } from "@/features/app-update/AppUpdateBanner";
import { PluginUpdateBanner } from "@/features/overview/PluginUpdateBanner";
import { RecentSessionsCard } from "@/features/overview/RecentSessionsCard";
import { StatusLineWarning } from "@/features/overview/StatusLineWarning";
import { LostRecordBanner } from "@/features/usage-history/components/LostRecordBanner";
import { UsageHistoryPausedBanner } from "@/features/usage-history/components/UsageHistoryPausedBanner";
import { useOverview } from "@/features/overview/api";
import {
  sessionsActiveInfo,
  sessionsIndexedInfo,
  tokensRecordedInfo,
  toolFailuresInfo,
} from "@/features/overview/homeInfo";
import {
  failureRateText,
  hasEnoughSample,
  MIN_SAMPLE,
  TOOL_FAILURE_WARNING_FROM_PERCENT,
  toolFailureLevel,
} from "@/features/overview/metricThresholds";
import { ThresholdBadge } from "@/features/overview/ThresholdBadge";
import { formatCompact, formatDateTime, formatInteger } from "@/lib/format";

const toolFailureContext = (failures: number, calls: number) =>
  hasEnoughSample(calls)
    ? `${failureRateText(failures, calls)} of ${formatInteger(calls)} tool calls, all history`
    : `of ${formatInteger(calls)} tool calls, all history. Too little data: needs ${MIN_SAMPLE} calls`;

/** One grid for the loaded tiles and their skeleton, so the two cannot differ. */
const KPI_GRID = "grid grid-cols-2 gap-3 lg:grid-cols-4";

const KpiSkeleton = () => (
  <div role="status" aria-label="Loading key figures" className={KPI_GRID}>
    {[0, 1, 2, 3].map((tile) => (
      <KpiTileSkeleton key={tile} />
    ))}
  </div>
);

const SessionsSkeleton = () => (
  <Card role="status" aria-label="Loading recent sessions">
    <CardHeader>
      <div className="flex h-6 items-center">
        <Skeleton className="h-[13px] w-44" />
      </div>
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
      <PageHeader title="Home" description="What needs your attention now, and your recent work." />
      <UsageHistoryPausedBanner />
      <LostRecordBanner />
      <AppUpdateBanner />
      <PluginUpdateBanner />
      {query.isPending ? (
        <KpiSkeleton />
      ) : query.data ? (
        <dl className={KPI_GRID}>
          <KpiTile
            label="Sessions active"
            icon={<Activity aria-hidden />}
            info={<InfoDialog label="sessions active" info={sessionsActiveInfo} icon={Activity} />}
            value={query.data.recentlyActiveSessions}
            format={formatInteger}
            context={`last 7 days, vs ${formatInteger(query.data.previousWeekActiveSessions)} in the 7 days before (lower bound)`}
          />
          <KpiTile
            label="Sessions indexed"
            icon={<Database aria-hidden />}
            info={<InfoDialog label="sessions indexed" info={sessionsIndexedInfo} icon={Database} />}
            value={query.data.totalSessions}
            format={formatInteger}
            context="all indexed history"
          />
          <KpiTile
            label="Tokens recorded"
            icon={<Hash aria-hidden />}
            info={<InfoDialog label="tokens recorded" info={tokensRecordedInfo} icon={Hash} />}
            value={query.data.totalTokens}
            format={formatCompact}
            context="all indexed history, not a balance"
          />
          <KpiTile
            label="Tool failures"
            icon={<Wrench aria-hidden />}
            info={<InfoDialog label="tool failures" info={toolFailuresInfo} icon={Wrench} />}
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
        <div className="space-y-3">
          <StatusLineWarning />
          <ClaudeAllowanceCard />
        </div>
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
