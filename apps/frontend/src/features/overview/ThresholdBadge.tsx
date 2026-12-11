import { OctagonAlert, TriangleAlert } from "lucide-react";
import { Badge } from "@/components/ui/badge";
import type { ThresholdLevel } from "@/features/overview/metricThresholds";

interface ThresholdBadgeProps {
  level: Exclude<ThresholdLevel, "none">;
  label: string;
  /** Text only a screen reader gets, for a label that is a figure and does not say what the level means. */
  srPrefix?: string;
  className?: string;
}

/** The status of a metric that is past a threshold of docs/metrics.md: an icon and text, never colour alone. */
export const ThresholdBadge = ({ level, label, srPrefix, className }: ThresholdBadgeProps) => (
  <Badge variant={level} size="dense" className={className}>
    {level === "destructive" ? <OctagonAlert aria-hidden /> : <TriangleAlert aria-hidden />}
    {srPrefix && <span className="sr-only">{srPrefix}</span>}
    {label}
  </Badge>
);
