import { cn } from "@/lib/utils";

interface MeterProps {
  /** A share from 0 to 100. */
  value: number;
  /** Names what the bar measures, for example "5-hour limit remaining". */
  label: string;
  /** The value as text, for example "75% remaining". The page shows the same text beside the bar. */
  valueText: string;
  /**
   * The bar colour: `warning` and `destructive` only where docs/metrics.md documents a threshold for the metric, and
   * always with the state as text beside the bar.
   */
  tone?: "default" | "warning" | "destructive";
  className?: string;
}

const toneFill = {
  default: "bg-primary",
  warning: "bg-warning",
  destructive: "bg-destructive",
} as const;

/** A labelled bar for a share of a limit (docs/design-system/components.md, "Progress"). The percentage is also text. */
export const Meter = ({ value, label, valueText, tone = "default", className }: MeterProps) => {
  const share = Math.min(100, Math.max(0, value));
  return (
    <div
      role="meter"
      aria-label={label}
      aria-valuemin={0}
      aria-valuemax={100}
      aria-valuenow={share}
      aria-valuetext={valueText}
      data-tone={tone}
      className={cn("h-2 w-full overflow-hidden rounded-full border border-border bg-muted", className)}
    >
      <div
        className={cn("h-full rounded-full transition-[width] duration-[600ms] ease-(--ease)", toneFill[tone])}
        style={{ width: `${share}%` }}
      />
    </div>
  );
};
