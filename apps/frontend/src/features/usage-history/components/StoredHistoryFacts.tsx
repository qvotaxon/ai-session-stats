import { Skeleton } from "@/components/ui/skeleton";
import { formatInteger, formatSize } from "@/lib/format";
import { useUsageHistory } from "../api";

const NOT_AVAILABLE = "not available";

/**
 * Where the stored history is and how much it is, shown beside a consent text about stored data (ADR-0021), never in
 * it. Nothing waits for it.
 */
export function StoredHistoryFacts() {
  const { data, isPending } = useUsageHistory();
  const summary = data?.summary;
  const facts = [
    { term: "Folder", value: data?.dataFolder },
    { term: "Months", value: summary && summary.months !== null ? formatInteger(summary.months) : undefined },
    { term: "Size", value: summary ? formatSize(summary.bytes) : undefined },
  ];

  return (
    <dl aria-label="Stored usage history" className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 rounded-md border p-3">
      {facts.map(({ term, value }) => (
        <div key={term} className="contents">
          <dt className="text-muted-foreground">{term}</dt>
          <dd className="min-w-0 break-all">
            {isPending ? <Skeleton className="h-4 w-24" /> : (value ?? NOT_AVAILABLE)}
          </dd>
        </div>
      ))}
    </dl>
  );
}
