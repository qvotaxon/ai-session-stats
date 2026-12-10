import { createColumnHelper, FlexRender, tableFeatures, useTable } from "@tanstack/react-table";
import { Link } from "@tanstack/react-router";
import { ArrowDown, ArrowUp, ArrowUpDown } from "lucide-react";
import { createContext, useContext, useMemo, useState, type KeyboardEvent, type MouseEvent } from "react";
import { handleListKeys } from "@/common/keyboard/keys";
import { TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { ReportStatusBadge } from "@/features/reports/components/ReportStatusBadge";
import { formatDateTime, formatInteger, formatRelative } from "@/lib/format";
import { cn } from "@/lib/utils";
import type { SessionSummary, SortDirection, SortField } from "../schemas";
import { Duration, ModelsCell, ProviderLabel, Tokens } from "./SessionCells";

// Sorting is server-side and driven by the parent, so the table needs no features beyond the core.
const features = tableFeatures({});
const columnHelper = createColumnHelper<typeof features, SessionSummary>();

/** The columns that stay while the detail panel is open; the panel repeats the rest. */
const PANEL_COLUMNS = new Set(["source", "title", "lastActivityAt", "totalTokens"]);
const NUMERIC_COLUMNS = new Set([
  "durationSeconds",
  "totalTokens",
  "toolCallCount",
  "hookCount",
  "guardCount",
  "subagentCount",
]);
const COLUMN_WIDTH: Record<string, string> = {
  source: "w-24",
  project: "w-32",
  lastActivityAt: "w-32",
  startedAt: "w-32",
  durationSeconds: "w-24",
  models: "w-32",
  totalTokens: "w-20",
  toolCallCount: "w-16",
  hookCount: "w-16",
  guardCount: "w-16",
  subagentCount: "w-20",
  latestReportStatus: "w-28",
};

interface SortableHeaderProps {
  label: string;
  field: SortField;
  sort: SortField;
  direction: SortDirection;
  onSort: (field: SortField) => void;
  alignEnd: boolean;
}

/** The arrow shows on hover and focus, and stays while the column is the sort. */
const SortableHeader = ({ label, field, sort, direction, onSort, alignEnd }: SortableHeaderProps) => {
  const active = sort === field;
  const Icon = !active ? ArrowUpDown : direction === "asc" ? ArrowUp : ArrowDown;
  return (
    <button
      type="button"
      onClick={() => onSort(field)}
      aria-label={`Sort by ${label}`}
      className={cn(
        "group/sort inline-flex h-6 items-center gap-1 rounded-sm text-xs font-medium outline-none hover:text-foreground focus-visible:ring-2 focus-visible:ring-ring",
        alignEnd && "flex-row-reverse",
        active && "text-foreground",
      )}
    >
      {label}
      <Icon
        className={cn(
          "size-3 transition-opacity",
          !active && "opacity-0 group-hover/sort:opacity-100 group-focus-visible/sort:opacity-100",
        )}
        aria-hidden
      />
    </button>
  );
};

/** Which row link is in the tab order. Context, so a change re-renders the cells without remounting them (and losing focus). */
const TabStopContext = createContext<{ tabStopId: string | undefined; onFocusRow: (id: string) => void }>({
  tabStopId: undefined,
  onFocusRow: () => undefined,
});

const TitleLink = ({ session }: { session: SessionSummary }) => {
  const { tabStopId, onFocusRow } = useContext(TabStopContext);
  return (
    <Link
      to="/sessions/$sessionId"
      params={{ sessionId: session.id }}
      search={(prev) => prev}
      data-list-item
      tabIndex={session.id === tabStopId ? 0 : -1}
      onFocus={() => onFocusRow(session.id)}
      className="block truncate rounded-sm font-medium outline-none focus-visible:ring-2 focus-visible:ring-ring"
    >
      {session.title || session.id}
    </Link>
  );
};

const RelativeTime = ({ iso }: { iso: string }) => (
  <time dateTime={iso} title={formatDateTime(iso)}>
    {formatRelative(iso)}
  </time>
);

interface SessionsTableProps {
  sessions: SessionSummary[];
  sort: SortField;
  direction: SortDirection;
  onSort: (field: SortField) => void;
  /** The session open in the detail panel, if any. */
  selectedId?: string;
  onOpen: (id: string) => void;
  /** Enter on the row that is already open widens the panel. */
  onWiden: () => void;
}

export const SessionsTable = ({
  sessions,
  sort,
  direction,
  onSort,
  selectedId,
  onOpen,
  onWiden,
}: SessionsTableProps) => {
  const panelOpen = selectedId !== undefined;
  const [focusedId, setFocusedId] = useState<string | null>(null);
  // One row link is in the tab order: the one with focus, else the open one, else the first.
  const tabStopId = [focusedId, selectedId].find((id) => sessions.some((s) => s.id === id)) ?? sessions[0]?.id;

  const columns = useMemo(() => {
    const header = (label: string, field: SortField) => () => (
      <SortableHeader
        label={label}
        field={field}
        sort={sort}
        direction={direction}
        onSort={onSort}
        alignEnd={NUMERIC_COLUMNS.has(field)}
      />
    );
    return columnHelper.columns([
      columnHelper.accessor("source", { header: "Source", cell: (c) => <ProviderLabel source={c.getValue()} /> }),
      columnHelper.accessor("title", {
        header: "Title",
        cell: (c) => <TitleLink session={c.row.original} />,
      }),
      columnHelper.accessor("project", {
        header: "Project",
        cell: (c) => <span className="block truncate text-muted-foreground">{c.getValue() ?? "–"}</span>,
      }),
      columnHelper.accessor((row) => row.lastActivityAt ?? row.startedAt, {
        id: "lastActivityAt",
        header: header("Last active", "lastActivityAt"),
        cell: (c) => <RelativeTime iso={c.getValue()} />,
      }),
      columnHelper.accessor("startedAt", {
        header: header("Started", "startedAt"),
        cell: (c) => <RelativeTime iso={c.getValue()} />,
      }),
      columnHelper.accessor("durationSeconds", {
        header: header("Duration", "durationSeconds"),
        cell: (c) => <Duration seconds={c.getValue()} />,
      }),
      columnHelper.accessor("models", { header: "Models", cell: (c) => <ModelsCell models={c.getValue()} /> }),
      columnHelper.accessor("totalTokens", {
        header: header("Tokens", "totalTokens"),
        cell: (c) => <Tokens value={c.getValue()} />,
      }),
      columnHelper.accessor("toolCallCount", {
        header: header("Tools", "toolCallCount"),
        cell: (c) => formatInteger(c.getValue()),
      }),
      columnHelper.accessor("hookCount", { header: "Hooks", cell: (c) => formatInteger(c.getValue()) }),
      columnHelper.accessor("guardCount", { header: "Guards", cell: (c) => formatInteger(c.getValue()) }),
      columnHelper.accessor("subagentCount", { header: "Subagents", cell: (c) => formatInteger(c.getValue()) }),
      columnHelper.accessor("latestReportStatus", {
        header: "Report",
        cell: (c) => <ReportStatusBadge status={c.getValue()} dense />,
      }),
    ]);
  }, [sort, direction, onSort]);

  const table = useTable({
    features,
    data: sessions,
    columns,
    getRowId: (row) => row.id,
  });

  const ariaSort = (columnId: string): "ascending" | "descending" | undefined =>
    columnId === sort ? (direction === "asc" ? "ascending" : "descending") : undefined;
  const visible = (columnId: string) => !panelOpen || PANEL_COLUMNS.has(columnId);

  const handleRowClick = (event: MouseEvent<HTMLTableRowElement>, id: string) => {
    // The title link navigates on its own, and a modified click is the browser's.
    if ((event.target as HTMLElement).closest("a")) return;
    onOpen(id);
  };

  const handleRowKeyDown = (event: KeyboardEvent<HTMLTableRowElement>, id: string) => {
    if (event.key === "Enter" && id === selectedId && !event.ctrlKey && !event.metaKey) {
      event.preventDefault();
      onWiden();
    }
  };

  return (
    // J/K and the arrow keys move between rows only while focus is inside the table (SC 2.1.4).
    <TabStopContext value={{ tabStopId, onFocusRow: setFocusedId }}>
      <table
        aria-label="Sessions"
        className={cn("w-full table-fixed", !panelOpen && "min-w-[1360px]")}
        onKeyDown={handleListKeys}
      >
        <TableHeader>
          {table.getHeaderGroups().map((group) => (
            <TableRow key={group.id} className="h-8 hover:bg-transparent">
              {group.headers
                .filter((h) => visible(h.column.id))
                .map((h) => (
                  <TableHead
                    key={h.id}
                    aria-sort={ariaSort(h.column.id)}
                    className={cn(
                      "sticky top-0 z-10 bg-background",
                      NUMERIC_COLUMNS.has(h.column.id) && "text-right",
                      COLUMN_WIDTH[h.column.id],
                    )}
                  >
                    <FlexRender header={h} />
                  </TableHead>
                ))}
            </TableRow>
          ))}
        </TableHeader>
        <TableBody>
          {table.getRowModel().rows.map((row) => {
            const selected = row.id === selectedId;
            return (
              <TableRow
                key={row.id}
                data-state={selected ? "selected" : undefined}
                data-session-id={row.id}
                onClick={(event) => handleRowClick(event, row.id)}
                onKeyDown={(event) => handleRowKeyDown(event, row.id)}
                className="cursor-pointer has-[a:focus-visible]:bg-hover"
              >
                {row
                  .getAllCells()
                  .filter((cell) => visible(cell.column.id))
                  .map((cell, index) => (
                    <TableCell
                      key={cell.id}
                      className={cn(
                        "truncate py-0",
                        NUMERIC_COLUMNS.has(cell.column.id) && "text-right tabular-nums",
                        (cell.column.id === "lastActivityAt" || cell.column.id === "startedAt") &&
                          "text-muted-foreground",
                        selected && index === 0 && "shadow-[inset_2px_0_0_var(--brand)]",
                      )}
                    >
                      <FlexRender cell={cell} />
                    </TableCell>
                  ))}
              </TableRow>
            );
          })}
        </TableBody>
      </table>
    </TabStopContext>
  );
};
