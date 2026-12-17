import { formatInteger } from "@/lib/format";

export interface CountListItem {
  name: string;
  /** `null` means the value is not available; it is shown as such, with no bar, never as a zero. */
  count: number | null;
}

interface CountListProps {
  items: readonly CountListItem[];
}

/** Name, value and proportional bar per row, in the given order: plain markup, so it is keyboard- and screen-reader-friendly. */
export const CountList = ({ items }: CountListProps) => {
  const max = Math.max(...items.map((item) => item.count ?? 0), 1);
  return (
    <ul className="space-y-2">
      {items.map((item) => (
        <li key={item.name} className="space-y-1">
          <div className="flex justify-between gap-2 text-sm">
            <span className="truncate">{item.name}</span>
            <span className="tabular-nums text-muted-foreground">
              {item.count === null ? "Not available" : formatInteger(item.count)}
            </span>
          </div>
          {item.count !== null && (
            <div data-slot="count-list-track" className="h-1.5 rounded-full bg-muted" aria-hidden>
              <div
                data-slot="count-list-bar"
                className="h-full rounded-full bg-chart-1"
                style={{ width: `${(item.count / max) * 100}%` }}
              />
            </div>
          )}
        </li>
      ))}
    </ul>
  );
};
