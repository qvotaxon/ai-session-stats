import { Skeleton } from "@/components/ui/skeleton";
import { formatInteger, formatSize } from "@/lib/format";
import { useUsageHistory, type UsageHistory } from "../api";

const NOT_AVAILABLE = "not available";

interface StoredFactsProps {
  label: string;
  usage: UsageHistory | undefined;
  loading?: boolean;
  /** Facts that stand between the months and the size. */
  more?: { term: string; value: string | undefined }[];
}

/** Where the stored history is and how much it is. A figure that is not known is never 0. */
export function StoredFacts({ label, usage, loading = false, more = [] }: StoredFactsProps) {
  const summary = usage?.summary;
  const facts = [
    { term: "Folder", value: usage?.dataFolder },
    { term: "Months", value: summary && summary.months !== null ? formatInteger(summary.months) : undefined },
    ...more,
    { term: "Size", value: summary ? formatSize(summary.bytes) : undefined },
  ];

  return (
    <dl aria-label={label} className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 rounded-md border p-3">
      {facts.map(({ term, value }) => (
        <div key={term} className="contents">
          <dt className="text-muted-foreground">{term}</dt>
          <dd className="min-w-0 break-all">
            {loading ? <Skeleton className="h-4 w-24" /> : (value ?? NOT_AVAILABLE)}
          </dd>
        </div>
      ))}
    </dl>
  );
}

/** The facts beside a consent text about stored data (ADR-0021), never in it. Nothing waits for them. */
export function StoredHistoryFacts() {
  const { data, isPending } = useUsageHistory();
  return <StoredFacts label="Stored usage history" usage={data} loading={isPending} />;
}
