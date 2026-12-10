import { Link } from "@tanstack/react-router";
import { Activity, ArrowRight } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Card, CardAction, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";
import { SourceBadge } from "@/features/sessions/components/SourceBadge";
import type { SessionSummary } from "@/features/sessions/schemas";
import { DEFAULT_SESSIONS_SEARCH } from "@/features/sessions/searchParams";
import { formatCompact, formatDateTime, formatInteger, formatRelative } from "@/lib/format";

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
                <Link
                  to="/sessions/$sessionId"
                  params={{ sessionId: session.id }}
                  className="min-w-0 truncate font-medium hover:underline"
                >
                  {session.title || session.id}
                </Link>
                <span className="min-w-0 truncate text-xs text-muted-foreground">
                  {session.project ?? "No project"}
                </span>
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
