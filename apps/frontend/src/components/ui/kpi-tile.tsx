import type { ReactNode } from "react";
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
  className?: string;
}

/**
 * A key value with its label and one line of context (docs/design-system/components.md, "KPI tile"). Render it inside
 * a `dl`. While the value counts up, screen readers get the final value instead of the changing one.
 */
export const KpiTile = ({ label, value, format, context, icon, status, className }: KpiTileProps) => {
  const { value: shown, settled } = useCountUp(value);
  return (
    <div data-slot="kpi-tile" className={cn("rounded-lg border bg-card px-3 py-2.5", className)}>
      <dt className="flex items-center gap-1.5 text-xs text-muted-foreground [&>svg]:size-3.5">
        {icon}
        {label}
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
      <dd className="mt-0.5 text-[11.5px] text-subtle-foreground">{context}</dd>
      {status && <dd className="mt-1.5">{status}</dd>}
    </div>
  );
};
