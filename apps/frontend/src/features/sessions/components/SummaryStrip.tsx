import { formatCompact, formatInteger } from "@/lib/format";
import type { SessionSummary } from "../schemas";

interface SummaryStripProps {
  sessions: SessionSummary[];
  totalCount: number;
}

/** Derived from the page on screen only, so no extra request is needed. Every figure names its basis. */
export const SummaryStrip = ({ sessions, totalCount }: SummaryStripProps) => {
  const tokens = sessions.reduce((sum, s) => sum + s.totalTokens, 0);
  const tools = sessions.reduce((sum, s) => sum + s.toolCallCount, 0);
  const items = [
    { label: "Sessions (matching)", value: formatInteger(totalCount) },
    { label: "Tokens on this page", value: formatCompact(tokens) },
    { label: "Tool calls on this page", value: formatInteger(tools) },
  ];
  return (
    <dl className="flex flex-wrap items-baseline gap-x-4 gap-y-1 text-xs text-muted-foreground">
      {items.map((item) => (
        <div key={item.label} className="flex items-baseline gap-1.5">
          <dt>{item.label}</dt>
          <dd className="text-sm font-semibold text-foreground tabular-nums">{item.value}</dd>
        </div>
      ))}
    </dl>
  );
};
