import { Link } from "@tanstack/react-router";
import { Activity, ArrowRight, ListTree } from "lucide-react";
import { useRef, useState } from "react";
import { Button } from "@/components/ui/button";
import { Card, CardAction, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";
import { InfoDialog } from "@/components/ui/info-dialog";
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip";
import { cn } from "@/lib/utils";
import { recentSessionsInfo } from "@/features/overview/homeInfo";
import { SourceBadge } from "@/features/sessions/components/SourceBadge";
import type { SessionSummary } from "@/features/sessions/schemas";
import { DEFAULT_SESSIONS_SEARCH } from "@/features/sessions/searchParams";
import { formatCompact, formatDateTime, formatInteger, formatRelative } from "@/lib/format";

/** The documented focus ring (components.md): 2 px `--ring` with a 2 px gap in the surface colour. */
const FOCUS_RING = "rounded-sm outline-none focus-visible:shadow-[0_0_0_2px_var(--card),0_0_0_4px_var(--ring)]";

const isTruncated = (element: HTMLElement | null) => element !== null && element.scrollWidth > element.clientWidth;

/**
 * Tooltips are for truncated text (components.md), so they open only when the text they repeat is cut off, checked at
 * the moment they would open. The link is the focusable element of the row, so its tooltip carries the title and the
 * project and opens when either is truncated; the project label's own hover tooltip opens when the label is.
 */
const RecentSessionRow = ({ session }: { session: SessionSummary }) => {
  const titleRef = useRef<HTMLAnchorElement>(null);
  const projectRef = useRef<HTMLSpanElement>(null);
  const [linkTipOpen, setLinkTipOpen] = useState(false);
  const [projectTipOpen, setProjectTipOpen] = useState(false);
  const when = session.lastActivityAt ?? session.startedAt;
  const title = session.title || session.id;
  const project = session.project ?? "No project";
  return (
    <li className="flex min-h-(--row-height) items-center gap-2 border-b px-3 last:border-b-0 hover:bg-hover">
      <SourceBadge source={session.source} dense />
      <Tooltip
        open={linkTipOpen}
        onOpenChange={(next) =>
          setLinkTipOpen(next && (isTruncated(titleRef.current) || isTruncated(projectRef.current)))
        }
      >
        <TooltipTrigger asChild>
          <Link
            ref={titleRef}
            to="/sessions/$sessionId"
            params={{ sessionId: session.id }}
            className={cn("min-w-0 truncate font-medium hover:underline", FOCUS_RING)}
          >
            {title}
          </Link>
        </TooltipTrigger>
        <TooltipContent>
          <p>{title}</p>
          <p className="opacity-80">{project}</p>
        </TooltipContent>
      </Tooltip>
      <Tooltip
        open={projectTipOpen}
        onOpenChange={(next) => setProjectTipOpen(next && isTruncated(projectRef.current))}
      >
        <TooltipTrigger asChild>
          <span ref={projectRef} className="min-w-0 max-w-[30%] shrink-[5] truncate text-xs text-muted-foreground">
            {project}
          </span>
        </TooltipTrigger>
        <TooltipContent>{project}</TooltipContent>
      </Tooltip>
      <span className="ml-auto shrink-0 text-xs text-muted-foreground tabular-nums">
        {formatCompact(session.totalTokens)} lifetime tokens · {formatInteger(session.toolCallCount)} tool calls ·{" "}
        <time dateTime={when} title={formatDateTime(when)}>
          {formatRelative(when)}
        </time>
      </span>
    </li>
  );
};

export const RecentSessionsCard = ({ sessions }: { sessions: SessionSummary[] }) => (
  <Card>
    <CardHeader>
      <CardTitle className="flex items-center gap-1">
        Recently active sessions{" "}
        <InfoDialog label="recently active sessions" info={recentSessionsInfo} icon={ListTree} />
      </CardTitle>
      <CardDescription>The last three sessions by activity, including resumed sessions.</CardDescription>
      <CardAction>
        <Button asChild variant="ghost" size="xs">
          <Link to="/sessions" search={DEFAULT_SESSIONS_SEARCH}>
            All sessions <ArrowRight aria-hidden />
          </Link>
        </Button>
      </CardAction>
    </CardHeader>
    <CardContent className="px-0">
      {sessions.length === 0 ? (
        <div className="flex flex-col items-center gap-1 px-3 py-6 text-center">
          <Activity className="size-5 text-subtle-foreground" aria-hidden />
          <p className="font-semibold">No sessions found</p>
          <p className="text-muted-foreground">Local Claude and Copilot sessions will appear here.</p>
        </div>
      ) : (
        <ul className="border-t">
          {sessions.map((session) => (
            <RecentSessionRow key={session.id} session={session} />
          ))}
        </ul>
      )}
    </CardContent>
  </Card>
);
