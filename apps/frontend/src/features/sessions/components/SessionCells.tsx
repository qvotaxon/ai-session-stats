import { Link } from "@tanstack/react-router";
import { formatCompact, formatDateTime, formatDuration, formatInteger, formatRelative } from "@/lib/format";
import { cn } from "@/lib/utils";
import type { SessionSource, SessionSummary } from "../schemas";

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

export const SessionTitleLink = ({ session }: { session: SessionSummary }) => (
  <Link
    to="/sessions/$sessionId"
    params={{ sessionId: session.id }}
    data-list-item
    className="line-clamp-2 font-medium break-words underline-offset-4 hover:underline focus-visible:rounded-sm focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none"
  >
    {session.title || session.id}
  </Link>
);

export const StartedAt = ({ iso }: { iso: string }) => (
  <time dateTime={iso} title={formatDateTime(iso)} className="whitespace-nowrap">
    {formatRelative(iso)}
    <span className="block text-xs text-muted-foreground">{formatDateTime(iso)}</span>
  </time>
);

export const ModelsCell = ({ models }: { models: string[] }) => {
  if (models.length === 0) return <span className="text-muted-foreground">–</span>;
  const [first, ...rest] = models;
  return (
    <span title={models.join(", ")} className="block max-w-[9rem] truncate">
      {first}
      {rest.length > 0 && <span className="text-muted-foreground"> +{rest.length}</span>}
    </span>
  );
};

export const Tokens = ({ value }: { value: number }) => (
  <span title={formatInteger(value)}>{formatCompact(value)}</span>
);

export const Duration = ({ seconds }: { seconds: number }) => <span>{formatDuration(seconds)}</span>;
