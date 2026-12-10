import { Link } from "@tanstack/react-router";
import { Activity, ArrowRight } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Card, CardAction, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip";
import { cn } from "@/lib/utils";
import { SourceBadge } from "@/features/sessions/components/SourceBadge";
import type { SessionSummary } from "@/features/sessions/schemas";
import { DEFAULT_SESSIONS_SEARCH } from "@/features/sessions/searchParams";
import { formatCompact, formatDateTime, formatInteger, formatRelative } from "@/lib/format";

/** The documented focus ring (components.md): 2 px `--ring` with a 2 px gap in the surface colour. */
const FOCUS_RING = "rounded-sm outline-none focus-visible:shadow-[0_0_0_2px_var(--card),0_0_0_4px_var(--ring)]";

export const RecentSessionsCard = ({ sessions }: { sessions: SessionSummary[] }) => (
  <Card>
    <CardHeader>
      <CardTitle>Recently active sessions</CardTitle>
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
          {sessions.map((session) => {
            const when = session.lastActivityAt ?? session.startedAt;
            return (
              <li
                key={session.id}
                className="flex min-h-(--row-height) items-center gap-2 border-b px-3 last:border-b-0 hover:bg-hover"
              >
                <SourceBadge source={session.source} dense />
                <Tooltip>
                  <TooltipTrigger asChild>
                    <Link
                      to="/sessions/$sessionId"
                      params={{ sessionId: session.id }}
                      className={cn("min-w-0 truncate font-medium hover:underline", FOCUS_RING)}
                    >
                      {session.title || session.id}
                    </Link>
                  </TooltipTrigger>
                  {/* The link is the focusable element of the row, so its tooltip also carries the project that
                      the (non-focusable) project label truncates. */}
                  <TooltipContent>
                    <p>{session.title || session.id}</p>
                    <p className="opacity-80">{session.project ?? "No project"}</p>
                  </TooltipContent>
                </Tooltip>
                <Tooltip>
                  <TooltipTrigger asChild>
                    <span className="min-w-0 max-w-[30%] shrink-[5] truncate text-xs text-muted-foreground">
                      {session.project ?? "No project"}
                    </span>
                  </TooltipTrigger>
                  <TooltipContent>{session.project ?? "No project"}</TooltipContent>
                </Tooltip>
                <span className="ml-auto shrink-0 text-xs text-muted-foreground tabular-nums">
                  {formatCompact(session.totalTokens)} lifetime tokens · {formatInteger(session.toolCallCount)} tool
                  calls ·{" "}
                  <time dateTime={when} title={formatDateTime(when)}>
                    {formatRelative(when)}
                  </time>
                </span>
              </li>
            );
          })}
        </ul>
      )}
    </CardContent>
  </Card>
);
