import { Link, Outlet, useNavigate, useParams, useSearch } from "@tanstack/react-router";
import { Inbox, Maximize2, Minimize2, X } from "lucide-react";
import { useCallback, useLayoutEffect, useRef, useState, type KeyboardEvent } from "react";
import { hasModifier, isTextEntry } from "@/common/keyboard/keys";
import { QueryErrorAlert } from "@/common/QueryErrorAlert";
import { PageHeader } from "@/components/layout/PageHeader";
import { Button } from "@/components/ui/button";
import { useSessionsList } from "@/features/sessions/hooks/useSessions";
import { PaginationBar } from "@/features/sessions/components/PaginationBar";
import { SessionsSkeleton } from "@/features/sessions/components/SessionsSkeleton";
import { SessionsTable } from "@/features/sessions/components/SessionsTable";
import { SessionsToolbar } from "@/features/sessions/components/SessionsToolbar";
import { SummaryStrip } from "@/features/sessions/components/SummaryStrip";
import type { SessionsSearch } from "@/features/sessions/searchParams";
import type { SortField } from "@/features/sessions/schemas";
import { cn } from "@/lib/utils";

/** List scroll position per filter set, so coming back to the page lands where the user was. */
const scrollMemory = new Map<string, number>();

/** Esc belongs to an open dialog, menu or list popup first. */
const inOverlay = (target: EventTarget | null) =>
  target instanceof Element && target.closest('[role="dialog"], [role="alertdialog"], [role="menu"], [role="listbox"]');

const SessionsPage = () => {
  const search = useSearch({ from: "/sessions" });
  const navigate = useNavigate({ from: "/sessions" });
  const { sessionId } = useParams({ strict: false });
  const open = sessionId !== undefined;
  const [widened, setWidened] = useState(false);
  const wide = open && widened;
  const listRef = useRef<HTMLDivElement>(null);

  const query = useSessionsList({
    page: search.page,
    pageSize: search.pageSize,
    source: search.source === "all" ? undefined : search.source,
    search: search.search,
    sort: search.sort,
    direction: search.direction,
  });

  const update = useCallback(
    (patch: Partial<SessionsSearch>) => {
      void navigate({ search: (prev) => ({ ...prev, ...patch }) });
    },
    [navigate],
  );

  const handleSort = useCallback(
    (field: SortField) => {
      update({
        sort: field,
        direction: field === search.sort && search.direction === "desc" ? "asc" : "desc",
        page: 1,
      });
    },
    [update, search.sort, search.direction],
  );

  const scrollKey = JSON.stringify(search);
  const loaded = query.data !== undefined;
  useLayoutEffect(() => {
    if (loaded && listRef.current) listRef.current.scrollTop = scrollMemory.get(scrollKey) ?? 0;
    // Restore once per filter set, not on every refresh of the same list.
  }, [loaded, scrollKey]);

  const openSession = useCallback(
    (id: string) => {
      void navigate({ to: "/sessions/$sessionId", params: { sessionId: id }, search: (prev) => prev });
    },
    [navigate],
  );

  const closePanel = useCallback(async () => {
    const closing = sessionId;
    setWidened(false);
    await navigate({ to: "/sessions", search: (prev) => prev });
    // Focus goes back to the row that was open, so the keyboard user keeps their place.
    listRef.current?.querySelector<HTMLElement>(`[data-session-id="${closing}"] [data-list-item]`)?.focus();
  }, [navigate, sessionId]);

  // Esc narrows a wide panel, then closes it. It is not a character key, so it is always on.
  const handleEscape = (event: KeyboardEvent<HTMLElement>) => {
    if (event.key !== "Escape" || event.defaultPrevented || hasModifier(event) || !open) return;
    if (isTextEntry(event.target) || inOverlay(event.target)) return;
    event.preventDefault();
    if (wide) setWidened(false);
    else void closePanel();
  };

  return (
    <div className="space-y-3">
      <PageHeader title="Sessions" description="Your Copilot and Claude CLI sessions, most recently active first." />

      <SessionsToolbar
        search={search.search}
        source={search.source}
        pageSize={search.pageSize}
        onSearchChange={(value) => update({ search: value, page: 1 })}
        onSourceChange={(value) => update({ source: value, page: 1 })}
        onPageSizeChange={(value) => update({ pageSize: value, page: 1 })}
      >
        {query.data && query.data.items.length > 0 && (
          <SummaryStrip sessions={query.data.items} totalCount={query.data.totalCount} />
        )}
      </SessionsToolbar>

      <div
        onKeyDown={handleEscape}
        className={cn(
          "grid gap-3 lg:h-[calc(100vh-14.5rem)] lg:min-h-96",
          open && (wide ? "lg:grid-cols-[minmax(0,1fr)_60%]" : "lg:grid-cols-[minmax(0,1fr)_minmax(24rem,36rem)]"),
        )}
      >
        <div className="flex min-h-0 min-w-0 flex-col gap-3">
          {query.isPending ? (
            <SessionsSkeleton />
          ) : query.isError ? (
            <QueryErrorAlert title="Could not load sessions" error={query.error} onRetry={() => void query.refetch()} />
          ) : query.data.items.length === 0 ? (
            <div className="flex flex-col items-center gap-1 rounded-lg border bg-card p-10 text-center">
              <Inbox className="size-5 text-subtle-foreground" aria-hidden />
              <p className="font-semibold">No sessions found</p>
              <p className="text-xs text-muted-foreground">Try a different search or source filter.</p>
            </div>
          ) : (
            <>
              <div
                ref={listRef}
                onScroll={(event) => scrollMemory.set(scrollKey, event.currentTarget.scrollTop)}
                aria-busy={query.isPlaceholderData}
                className="min-h-0 flex-1 overflow-auto rounded-lg border bg-card"
              >
                <SessionsTable
                  sessions={query.data.items}
                  sort={search.sort}
                  direction={search.direction}
                  onSort={handleSort}
                  selectedId={sessionId}
                  onOpen={openSession}
                  onWiden={() => setWidened((value) => !value)}
                />
              </div>
              <PaginationBar
                page={query.data.page}
                pageSize={query.data.pageSize}
                totalCount={query.data.totalCount}
                totalPages={query.data.totalPages}
                onPageChange={(page) => update({ page })}
              />
            </>
          )}
        </div>

        {open && (
          <aside
            aria-label="Session detail"
            data-width={wide ? "wide" : "narrow"}
            className="flex min-h-0 min-w-0 flex-col overflow-hidden rounded-lg border bg-card"
          >
            <div className="flex shrink-0 items-center justify-end gap-1 border-b px-2 py-1">
              <Button
                variant="ghost"
                size="icon-xs"
                aria-label={wide ? "Narrow the panel" : "Widen the panel"}
                aria-pressed={wide}
                onClick={() => setWidened((value) => !value)}
              >
                {wide ? <Minimize2 aria-hidden /> : <Maximize2 aria-hidden />}
              </Button>
              <Button asChild variant="ghost" size="icon-xs">
                <Link
                  to="/sessions"
                  search={(prev) => prev}
                  aria-label="Close the panel"
                  onClick={() => setWidened(false)}
                >
                  <X aria-hidden />
                </Link>
              </Button>
            </div>
            <div className="@container min-h-0 flex-1 overflow-auto">
              <Outlet />
            </div>
          </aside>
        )}
      </div>
    </div>
  );
};

export default SessionsPage;
