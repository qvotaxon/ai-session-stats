import { Badge } from "@/components/ui/badge";
import { cn } from "@/lib/utils";
import type { SessionSource } from "../schemas";

const LABEL: Record<SessionSource, string> = { copilot: "Copilot", claude: "Claude" };
/** The provider tokens of docs/design-system/foundations.md: a dot next to the name, never the only signal. */
const DOT: Record<SessionSource, string> = { copilot: "bg-provider-copilot", claude: "bg-provider-claude" };

/** `dense` is the 18 px badge for table rows (docs/design-system/components.md). */
export const SourceBadge = ({ source, dense = false }: { source: SessionSource; dense?: boolean }) => (
  <Badge variant="neutral" size={dense ? "dense" : "default"} className="font-medium">
    <span aria-hidden className={cn("size-2 shrink-0 rounded-full", DOT[source])} />
    {LABEL[source]}
  </Badge>
);
