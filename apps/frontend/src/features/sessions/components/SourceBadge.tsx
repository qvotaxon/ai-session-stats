import { Badge } from "@/components/ui/badge";
import { cn } from "@/lib/utils";
import type { SessionSource } from "../schemas";

const LABEL: Record<SessionSource, string> = { copilot: "Copilot", claude: "Claude" };
const STYLE: Record<SessionSource, string> = {
  copilot: "bg-chart-1/15 text-chart-1",
  claude: "bg-chart-3/20 text-chart-3",
};

/** `dense` is the 18 px badge for table rows (docs/design-system/components.md). */
export const SourceBadge = ({ source, dense = false }: { source: SessionSource; dense?: boolean }) => (
  <Badge
    variant="outline"
    size={dense ? "dense" : "default"}
    className={cn("border-transparent font-medium", STYLE[source])}
  >
    {LABEL[source]}
  </Badge>
);
