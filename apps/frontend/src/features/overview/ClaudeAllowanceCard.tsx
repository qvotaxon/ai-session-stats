import { Gauge, TriangleAlert } from "lucide-react";
import { QueryErrorAlert } from "@/common/QueryErrorAlert";
import { Badge } from "@/components/ui/badge";
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";
import { InfoDialog } from "@/components/ui/info-dialog";
import { Meter } from "@/components/ui/meter";
import { Skeleton } from "@/components/ui/skeleton";
import { useClaudeAllowance, type ClaudeAllowance } from "@/features/overview/api";
import { claudeAllowanceInfo } from "@/features/overview/homeInfo";
import { allowanceLevel, formatTenths, remainingTenths } from "@/features/overview/metricThresholds";
import { ThresholdBadge } from "@/features/overview/ThresholdBadge";
import { formatDateTime } from "@/lib/format";

type AllowanceWindowValue = NonNullable<ClaudeAllowance["fiveHour"]>;

const STATUS_TEXT = { warning: "Low", destructive: "Very low" } as const;

const AllowanceWindow = ({ label, value }: { label: string; value: AllowanceWindowValue }) => {
  const remaining = remainingTenths(value.usedPercentage);
  const text = `${formatTenths(remaining)} remaining`;
  const level = allowanceLevel(remaining);
  return (
    <div className="space-y-1.5">
      <div className="flex items-center justify-between gap-2">
        <span className="font-medium">{label}</span>
        <span className="flex items-center gap-2">
          {level !== "none" && <ThresholdBadge level={level} label={STATUS_TEXT[level]} />}
          <span className="tabular-nums">{text}</span>
        </span>
      </div>
      <Meter
        value={remaining / 10}
        label={`${label} remaining`}
        valueText={level === "none" ? text : `${text}, ${STATUS_TEXT[level].toLowerCase()}`}
        tone={level === "none" ? "default" : level}
      />
      <p className="text-xs text-muted-foreground">
        {value.resetsAt ? `Resets ${formatDateTime(value.resetsAt)}` : "Reset time not available"}
      </p>
    </div>
  );
};

const AllowanceSkeleton = () => (
  <div role="status" aria-label="Loading Claude allowance" className="space-y-4">
    {[0, 1].map((row) => (
      <div key={row} className="space-y-1.5">
        <div className="flex h-[19px] items-center">
          <Skeleton className="h-3.5 w-1/2" />
        </div>
        <Skeleton className="h-2 w-full rounded-full" />
        <div className="flex h-4 items-center">
          <Skeleton className="h-3 w-1/3" />
        </div>
      </div>
    ))}
    <div className="flex h-4 items-center">
      <Skeleton className="h-3 w-2/5" />
    </div>
  </div>
);

export const ClaudeAllowanceCard = () => {
  const query = useClaudeAllowance();
  const data = query.data;
  const hasWindows = Boolean(data?.fiveHour ?? data?.sevenDay);

  return (
    <Card>
      <CardHeader>
        <CardTitle className="flex items-center gap-1">
          Claude allowance <InfoDialog label="Claude allowance" info={claudeAllowanceInfo} icon={Gauge} />
        </CardTitle>
        <CardDescription>Subscription usage limits reported by Claude Code</CardDescription>
      </CardHeader>
      <CardContent className="space-y-4">
        {query.isPending ? (
          <AllowanceSkeleton />
        ) : query.isError ? (
          <QueryErrorAlert
            title="Could not load Claude allowance"
            error={query.error}
            onRetry={() => void query.refetch()}
          />
        ) : (
          <>
            {data?.fiveHour && <AllowanceWindow label="5-hour limit" value={data.fiveHour} />}
            {data?.sevenDay && <AllowanceWindow label="7-day limit" value={data.sevenDay} />}
            {data && !hasWindows && (
              <div className="flex flex-col items-center gap-1 py-4 text-center">
                <Gauge className="size-5 text-subtle-foreground" aria-hidden />
                <p className="font-semibold">
                  {data.status === "available" ? "No subscription limits reported" : "Allowance not available"}
                </p>
                {data.message && <p className="text-muted-foreground">{data.message}</p>}
              </div>
            )}
            {data && hasWindows && data.message && <p className="text-muted-foreground">{data.message}</p>}
            {data?.updatedAt && (
              <p className="flex flex-wrap items-center gap-2 text-xs text-muted-foreground">
                Last updated {formatDateTime(data.updatedAt)}
                {data.status === "stale" && (
                  <Badge variant="warning" size="dense">
                    <TriangleAlert aria-hidden />
                    Stale
                  </Badge>
                )}
              </p>
            )}
          </>
        )}
      </CardContent>
    </Card>
  );
};
