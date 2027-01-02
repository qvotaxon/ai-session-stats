import type { ReactNode } from "react";
import { Skeleton } from "@/components/ui/skeleton";
import { useCountUp } from "@/lib/useCountUp";
import { cn } from "@/lib/utils";

interface KpiTileProps {
  label: string;
  /** The key value. It counts up each time the tile mounts, not when the value refreshes. */
  value: number;
  format: (value: number) => string;
  /** One line of context: the unit and basis, a sample size, or a comparison the metric definition allows. */
  context: ReactNode;
  icon?: ReactNode;
  /** A status badge (text and icon) for a threshold that docs/metrics.md documents. Colour never carries it alone. */
  status?: ReactNode;
  /** An info button after the label. It takes no height, so the tile stays as tall as its skeleton. */
  info?: ReactNode;
  className?: string;
}

/**
 * A key value with its label and one line of context (docs/design-system/components.md, "KPI tile"). Render it inside
 * a `dl`. While the value counts up, screen readers get the final value instead of the changing one.
 */
export const KpiTile = ({ label, value, format, context, icon, status, info, className }: KpiTileProps) => {
  const { value: shown, settled } = useCountUp(value);
  return (
    <div data-slot="kpi-tile" className={cn("rounded-lg border bg-card px-3 py-2.5", className)}>
      <dt className="flex items-center gap-1.5 text-xs text-muted-foreground [&>svg]:size-3.5">
        {icon}
        {label}
        {info && <span className="-my-1 flex">{info}</span>}
      </dt>
      <dd className="mt-1 text-[22px] leading-tight font-semibold tracking-[-0.02em] tabular-nums">
        {settled ? (
          format(value)
        ) : (
          <>
            <span aria-hidden>{format(Math.round(shown))}</span>
            <span className="sr-only">{format(value)}</span>
          </>
        )}
      </dd>
      <dd data-slot="kpi-tile-context" className="mt-0.5 min-h-[2lh] text-[11.5px] text-subtle-foreground">
        {context}
      </dd>
      {status !== undefined && (
        <dd data-slot="kpi-tile-status" className="mt-1.5 flex h-[18px] items-center">
          {status}
        </dd>
      )}
    </div>
  );
};

/**
 * The loading shape of a tile with a status slot. It has the same boxes as `KpiTile` (the context line reserves two
 * lines, the status row one badge), so a loaded tile is as tall as its skeleton and the page does not shift.
 */
export const KpiTileSkeleton = () => (
  <div className="rounded-lg border bg-card px-3 py-2.5">
    <div className="flex h-4 items-center">
      <Skeleton className="h-3 w-2/3" />
    </div>
    <div className="mt-1 flex h-[27.5px] items-center">
      <Skeleton className="h-[22px] w-1/3" />
    </div>
    <div className="mt-0.5 flex min-h-[2lh] flex-col text-[11.5px]">
      <div className="flex h-[1lh] items-center">
        <Skeleton className="h-2.5 w-3/4" />
      </div>
      <div className="flex h-[1lh] items-center">
        <Skeleton className="h-2.5 w-1/2" />
      </div>
    </div>
    <div className="mt-1.5 h-[18px]" />
  </div>
);
