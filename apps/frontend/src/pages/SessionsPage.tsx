import { Outlet, useNavigate, useParams, useSearch } from "@tanstack/react-router";
import { Inbox, Maximize2, Minimize2, X } from "lucide-react";
import { useCallback, useLayoutEffect, useMemo, useRef, useState, type KeyboardEvent } from "react";
import { hasModifier, isTextEntry } from "@/common/keyboard/keys";
import { QueryErrorAlert } from "@/common/QueryErrorAlert";
import { PageHeader } from "@/components/layout/PageHeader";
import { Button } from "@/components/ui/button";
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip";
import { useSessionsList } from "@/features/sessions/hooks/useSessions";
import { PaginationBar } from "@/features/sessions/components/PaginationBar";
import { SessionsSkeleton } from "@/features/sessions/components/SessionsSkeleton";
import { SessionsTable } from "@/features/sessions/components/SessionsTable";
import { SessionsToolbar } from "@/features/sessions/components/SessionsToolbar";
import { SummaryStrip } from "@/features/sessions/components/SummaryStrip";
import { recallScroll, rememberScroll } from "@/features/sessions/scrollMemory";
import { SessionPanelContext } from "@/features/sessions/sessionPanelContext";
import type { SessionsSearch } from "@/features/sessions/searchParams";
import { keepSearch, searchText } from "@/features/sessions/searchTexts";
import type { SortField } from "@/features/sessions/schemas";
import { cn } from "@/lib/utils";
import { useElementWidth } from "@/lib/useElementWidth";
import { useMediaQuery } from "@/lib/useMediaQuery";

/** Without a measurement (tests) the list counts as wide, so every column shows. */
const UNMEASURED_WIDTH = 2000;

/** Esc belongs to an open dialog, menu or list popup first. */
const inOverlay = (target: EventTarget | null) =>
  target instanceof Element && target.closest('[role="dialog"], [role="alertdialog"], [role="menu"], [role="listbox"]');

const SessionsPage = () => {
  const search = useSearch({ from: "/sessions" });
  const navigate = useNavigate();
  const { sessionId } = useParams({ strict: false });
  const open = sessionId !== undefined;
  const [widened, setWidened] = useState(false);
  const wide = open && widened;
  const listRef = useRef<HTMLDivElement>(null);
  const columnRef = useRef<HTMLDivElement>(null);
  const listWidth = useElementWidth(columnRef, UNMEASURED_WIDTH);
  const reducedMotion = useMediaQuery("(prefers-reduced-motion: reduce)");
  const text = searchText(search.searchKey);

  const query = useSessionsList({
    page: search.page,
    pageSize: search.pageSize,
    source: search.source === "all" ? undefined : search.source,
    search: text,
    sort: search.sort,
    direction: search.direction,
  });

  // A change to the list (sort, filter, page, search) stays on the current route, so an open session stays open
  // even when the new filter no longer lists it: the panel follows the URL, not the list.
  const update = useCallback(
    (patch: Partial<SessionsSearch>) => {
      void (sessionId === undefined
        ? navigate({ from: "/sessions", to: "/sessions", search: (prev) => ({ ...prev, ...patch }) })
        : navigate({
            from: "/sessions",
            to: "/sessions/$sessionId",
            params: { sessionId },
            search: (prev) => ({ ...prev, ...patch }),
          }));
    },
    [navigate, sessionId],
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

  // The text, not its key: typing the same search again is the same filter set.
  const scrollKey = JSON.stringify({ ...search, searchKey: undefined, search: text });
  const loaded = query.data !== undefined;
  useLayoutEffect(() => {
    if (loaded && listRef.current) listRef.current.scrollTop = recallScroll(scrollKey);
    // Restore once per filter set, not on every refresh of the same list.
  }, [loaded, scrollKey]);

  // The row of this session; when it is not in the list (a missing session, or a filter that removed it), the list's
  // tab-stop row, else the table, so focus never falls to the page.
  const focusRow = useCallback((id: string | undefined) => {
    const list = listRef.current;
    const target =
      list?.querySelector<HTMLElement>(`[data-session-id="${id}"] [data-list-item]`) ??
      list?.querySelector<HTMLElement>('[data-list-item][tabindex="0"]') ??
      list?.querySelector<HTMLElement>("table");
    target?.focus();
  }, []);

  // Opening with the mouse leaves focus outside the list, where Esc and J/K do nothing: put it on the row's link.
  const openSession = useCallback(
    async (id: string) => {
      await navigate({
        from: "/sessions",
        to: "/sessions/$sessionId",
        params: { sessionId: id },
        search: (prev) => prev,
      });
      focusRow(id);
    },
    [navigate, focusRow],
  );

  const closePanel = useCallback(async () => {
    const closing = sessionId;
    setWidened(false);
    await navigate({ from: "/sessions", to: "/sessions", search: (prev) => prev });
    // Focus goes back to the row that was open, so the keyboard user keeps their place (WCAG 2.4.3).
    focusRow(closing);
  }, [navigate, sessionId, focusRow]);
  const panel = useMemo(() => ({ close: () => void closePanel() }), [closePanel]);

  // Esc narrows a wide panel, then closes it. It is not a character key, so it is always on.
  const handleEscape = (event: KeyboardEvent<HTMLElement>) => {
    // Not `defaultPrevented`: a row tooltip that has focus dismisses itself on Esc and marks the event, and the
    // panel should still close on that same press. Overlays with focus inside are skipped below.
    if (event.key !== "Escape" || hasModifier(event) || !open) return;
    if (isTextEntry(event.target) || inOverlay(event.target)) return;
    event.preventDefault();
    if (wide) setWidened(false);
    else void closePanel();
  };

  return (
    <div className="space-y-3" onKeyDown={handleEscape}>
      <PageHeader title="Sessions" description="Your Copilot and Claude CLI sessions, most recently active first." />

      <SessionsToolbar
        search={text}
        source={search.source}
        pageSize={search.pageSize}
        onSearchChange={(value) => update({ searchKey: keepSearch(value), page: 1 })}
        onSourceChange={(value) => update({ source: value, page: 1 })}
        onPageSizeChange={(value) => update({ pageSize: value, page: 1 })}
      >
        {query.data && query.data.items.length > 0 && (
          <SummaryStrip sessions={query.data.items} totalCount={query.data.totalCount} />
        )}
      </SessionsToolbar>

      <div
        className={cn(
          "grid gap-3 lg:h-[calc(100vh-14.5rem)] lg:min-h-96",
          open && (wide ? "lg:grid-cols-[minmax(0,1fr)_60%]" : "lg:grid-cols-[minmax(0,1fr)_minmax(24rem,36rem)]"),
        )}
      >
        <div ref={columnRef} className="flex min-h-0 min-w-0 flex-col gap-3">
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
                onScroll={(event) => rememberScroll(scrollKey, event.currentTarget.scrollTop)}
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
                  listWidth={listWidth}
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
            className={cn(
              "flex min-h-0 min-w-0 flex-col overflow-hidden rounded-lg border bg-card",
              !reducedMotion && "si-panel-in",
            )}
          >
            <div className="flex shrink-0 items-center justify-end gap-1 border-b px-2 py-1">
              <Tooltip>
                <TooltipTrigger asChild>
                  <Button
                    variant="ghost"
                    size="icon-xs"
                    aria-label={wide ? "Narrow the panel" : "Widen the panel"}
                    aria-pressed={wide}
                    onClick={() => setWidened((value) => !value)}
                  >
                    {wide ? <Minimize2 aria-hidden /> : <Maximize2 aria-hidden />}
                  </Button>
                </TooltipTrigger>
                <TooltipContent>{wide ? "Narrow the panel" : "Widen the panel"}</TooltipContent>
              </Tooltip>
              <Tooltip>
                <TooltipTrigger asChild>
                  <Button variant="ghost" size="icon-xs" aria-label="Close the panel" onClick={panel.close}>
                    <X aria-hidden />
                  </Button>
                </TooltipTrigger>
                <TooltipContent>Close the panel (Esc)</TooltipContent>
              </Tooltip>
            </div>
            <div className="@container min-h-0 flex-1 overflow-auto">
              <SessionPanelContext value={panel}>
                <Outlet />
              </SessionPanelContext>
            </div>
          </aside>
        )}
      </div>
    </div>
  );
};

export default SessionsPage;
