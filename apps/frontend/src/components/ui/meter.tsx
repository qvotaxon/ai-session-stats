import { cn } from "@/lib/utils";

interface MeterProps {
  /** A share from 0 to 100. */
  value: number;
  /** Names what the bar measures, for example "5-hour limit remaining". */
  label: string;
  /** The value as text, for example "75% remaining". The page shows the same text beside the bar. */
  valueText: string;
  className?: string;
}

/** A labelled bar for a share of a limit (docs/design-system/components.md, "Progress"). The percentage is also text. */
export const Meter = ({ value, label, valueText, className }: MeterProps) => {
  const share = Math.min(100, Math.max(0, value));
  return (
    <div
      role="meter"
      aria-label={label}
      aria-valuemin={0}
      aria-valuemax={100}
      aria-valuenow={share}
      aria-valuetext={valueText}
      className={cn("h-2 w-full overflow-hidden rounded-full border border-border bg-muted", className)}
    >
      <div
        className="h-full rounded-full bg-primary transition-[width] duration-[600ms] ease-(--ease)"
        style={{ width: `${share}%` }}
      />
    </div>
  );
};
