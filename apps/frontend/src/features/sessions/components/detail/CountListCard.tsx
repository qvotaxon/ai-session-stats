import { CountList } from "@/components/ui/count-list";
import { countListSummary } from "@/components/ui/count-list-summary";
import { ChartCard } from "./ChartCard";

interface NameCount {
  name: string;
  count: number;
}

interface CountListCardProps {
  title: string;
  description: string;
  items: NameCount[];
  emptyMessage: string;
}

/** Ranked list with proportional bars: sorted by count here, drawn in the given order by CountList. */
export const CountListCard = ({ title, description, items, emptyMessage }: CountListCardProps) => {
  const sorted = [...items].sort((a, b) => b.count - a.count);
  return (
    <ChartCard
      title={title}
      description={description}
      summary={countListSummary(sorted)}
      empty={sorted.length === 0}
      emptyMessage={emptyMessage}
    >
      <CountList items={sorted} />
    </ChartCard>
  );
};
