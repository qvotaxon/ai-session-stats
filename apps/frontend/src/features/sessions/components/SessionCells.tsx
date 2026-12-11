import { formatCompact, formatDuration, formatInteger } from "@/lib/format";
import { cn } from "@/lib/utils";
import type { SessionSource } from "../schemas";

const PROVIDER_NAME: Record<SessionSource, string> = { copilot: "Copilot", claude: "Claude" };

/** The provider colour as a small dot next to the name; the colour never stands alone (foundations.md, Providers). */
export const ProviderLabel = ({ source }: { source: SessionSource }) => (
  <span className="inline-flex items-center gap-1.5">
    <span
      aria-hidden
      className={cn("size-2 shrink-0 rounded-full", source === "claude" ? "bg-provider-claude" : "bg-provider-copilot")}
    />
    {PROVIDER_NAME[source]}
  </span>
);

export const Tokens = ({ value }: { value: number }) => (
  <span title={formatInteger(value)}>{formatCompact(value)}</span>
);

export const Duration = ({ seconds }: { seconds: number }) => <span>{formatDuration(seconds)}</span>;
