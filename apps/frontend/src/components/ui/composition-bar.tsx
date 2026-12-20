import { cn } from "@/lib/utils";

export interface CompositionSegment {
  /** Identifies the part, for example `smooth`. */
  id: string;
  /** The word the legend shows. */
  label: string;
  /** The part's size. Only its share of the sum is drawn. */
  value: number;
  /** The part's figure as text, shown in the legend, so colour and length are never the only carrier. */
  valueText: string;
  /** A token background class for the segment, such as `bg-chart-1`. */
  className: string;
}

/**
 * One stacked bar with a legend, for the parts of a whole (docs/design-system/components.md, "Composition bar").
 * Segments are drawn in the order given, with a gap between them; every part is also named in the legend with its
 * figure as text.
 */
export const CompositionBar = ({ segments, className }: { segments: CompositionSegment[]; className?: string }) => (
  <div className={cn("space-y-2", className)} data-slot="composition-bar">
    <div className="flex h-3 w-full gap-0.5 overflow-hidden rounded-sm" aria-hidden="true">
      {segments.map(({ id, value, className: fill }) => (
        <div key={id} data-segment={id} className={fill} style={{ flexGrow: value, flexBasis: 0 }} />
      ))}
    </div>
    <ul className="space-y-1 text-sm">
      {segments.map(({ id, label, valueText }) => (
        <li key={id} className="flex justify-between gap-2">
          <span>{label}</span>
          <span className="tabular-nums">{valueText}</span>
        </li>
      ))}
    </ul>
  </div>
);
