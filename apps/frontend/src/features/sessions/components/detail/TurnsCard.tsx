import { CountList } from "@/components/ui/count-list";
import { countListSummary } from "@/components/ui/count-list-summary";
import type { SessionDetail } from "../../schemas";
import { ChartCard } from "./ChartCard";

/** Assistant turns of the main agent and of subagents, in that fixed order. A missing subagent count is not a zero. */
export const TurnsCard = ({ turns }: { turns: SessionDetail["turns"] }) => {
  const items = [
    { name: "Main agent", count: turns.assistant },
    { name: "Subagents", count: turns.subagentAssistant },
  ];
  return (
    <ChartCard
      title="Assistant turns"
      description="Assistant turns by main agent and subagents"
      summary={countListSummary(items)}
      empty={turns.assistant === 0 && turns.subagentAssistant === 0}
      emptyMessage="No assistant turns were recorded."
    >
      <CountList items={items} />
    </ChartCard>
  );
};
