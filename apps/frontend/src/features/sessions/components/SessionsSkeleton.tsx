import { Skeleton } from "@/components/ui/skeleton";

const ROWS = ["a", "b", "c", "d", "e", "f", "g", "h"] as const;

/** Rows in the shape of the table that is loading, inside the same card. */
export const SessionsSkeleton = () => (
  <div className="divide-y rounded-lg border bg-card" role="status" aria-label="Loading sessions">
    {ROWS.map((key) => (
      <div key={key} className="flex h-(--row-height) items-center gap-4 px-3">
        <Skeleton className="h-3 w-16" />
        <Skeleton className="h-3 flex-1" />
        <Skeleton className="h-3 w-20" />
        <Skeleton className="h-3 w-12" />
      </div>
    ))}
  </div>
);
