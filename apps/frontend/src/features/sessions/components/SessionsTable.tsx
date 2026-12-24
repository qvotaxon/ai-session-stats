import { createColumnHelper, FlexRender, tableFeatures, useTable } from "@tanstack/react-table";
import { Link } from "@tanstack/react-router";
import { ArrowDown, ArrowUp, ArrowUpDown } from "lucide-react";
import {
  createContext,
  useContext,
  useMemo,
  useState,
  type KeyboardEvent,
  type MouseEvent,
  type ReactNode,
} from "react";
import { handleListKeys } from "@/common/keyboard/keys";
import { TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip";
import { ReportStatusBadge } from "@/features/reports/components/ReportStatusBadge";
import { lastInputWasKeyboard } from "@/lib/inputModality";
import { formatDateTime, formatInteger, formatRelative } from "@/lib/format";
import { cn } from "@/lib/utils";
import type { SessionSummary, SortDirection, SortField } from "../schemas";
import { Duration, ProviderLabel, Tokens } from "./SessionCells";
import { COLUMN_WIDTH, visibleColumnIds } from "./sessionColumns";

// Sorting is server-side and driven by the parent, so the table needs no features beyond the core.
const features = tableFeatures({});
const columnHelper = createColumnHelper<typeof features, SessionSummary>();

const NUMERIC_COLUMNS = new Set([
  "durationSeconds",
  "totalTokens",
  "toolCallCount",
  "hookCount",
  "guardCount",
  "subagentCount",
]);

/** The documented focus ring: 2 px `--ring` with a 2 px gap in the surface colour (components.md). */
const RING =
  "outline-none focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-2 focus-visible:ring-offset-card";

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
        "group/sort inline-flex h-6 items-center gap-1 rounded-sm text-xs font-medium hover:text-foreground",
        RING,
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

/**
 * A tooltip for text that may be cut off: it opens only while the text is truncated, and for focus only when the focus
 * came from the keyboard (a click that focuses the row's link by script must not cover the row above).
 */
const TruncationTip = ({
  full,
  children,
}: {
  full: string;
  children: (ref: (element: HTMLElement | null) => void) => ReactNode;
}) => {
  const [open, setOpen] = useState(false);
  const [element, setElement] = useState<HTMLElement | null>(null);
  const handleOpenChange = (next: boolean) => {
    if (next && element) {
      if (element.scrollWidth <= element.clientWidth) return;
      const viaFocus = document.activeElement === element && !element.matches(":hover");
      if (viaFocus && !lastInputWasKeyboard()) return;
    }
    setOpen(next);
  };
  return (
    <Tooltip open={open} onOpenChange={handleOpenChange}>
      <TooltipTrigger asChild>{children(setElement)}</TooltipTrigger>
      <TooltipContent>{full}</TooltipContent>
    </Tooltip>
  );
};

const Truncated = ({ text, full = text, className }: { text: string; full?: string; className?: string }) => (
  <TruncationTip full={full}>
    {(ref) => (
      <span ref={ref} className={cn("block truncate", className)}>
        {text}
      </span>
    )}
  </TruncationTip>
);

/** Which row link is in the tab order. Context, so a change re-renders the cells without remounting them (and losing focus). */
const TabStopContext = createContext<{ tabStopId: string | undefined; onFocusRow: (id: string) => void }>({
  tabStopId: undefined,
  onFocusRow: () => undefined,
});

const TitleLink = ({ session }: { session: SessionSummary }) => {
  const { tabStopId, onFocusRow } = useContext(TabStopContext);
  const text = session.title || session.id;
  return (
    <TruncationTip full={text}>
      {(ref) => (
        <Link
          ref={ref}
          from="/sessions"
          to="/sessions/$sessionId"
          params={{ sessionId: session.id }}
          search={(prev) => prev}
          data-list-item
          tabIndex={session.id === tabStopId ? 0 : -1}
          onFocus={() => onFocusRow(session.id)}
          className={cn("block truncate rounded-sm font-medium", RING)}
        >
          {text}
        </Link>
      )}
    </TruncationTip>
  );
};

const RelativeTime = ({ iso }: { iso: string }) => (
  <time dateTime={iso} title={formatDateTime(iso)}>
    {formatRelative(iso)}
  </time>
);

const modelsText = (models: string[]) => {
  const [first, ...rest] = models;
  return first === undefined ? "–" : rest.length > 0 ? `${first} +${rest.length}` : first;
};

interface SessionsTableProps {
  sessions: SessionSummary[];
  sort: SortField;
  direction: SortDirection;
  onSort: (field: SortField) => void;
  /** The session open in the detail panel, if any. */
  selectedId?: string;
  onOpen: (id: string) => void | Promise<void>;
  /** Enter on the row that is already open widens the panel. */
  onWiden: () => void;
  /** Width of the list in px: the columns that do not fit are left out, so the table never scrolls sideways. */
  listWidth: number;
}

export const SessionsTable = ({
  sessions,
  sort,
  direction,
  onSort,
  selectedId,
  onOpen,
  onWiden,
  listWidth,
}: SessionsTableProps) => {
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
      columnHelper.accessor("title", { header: "Title", cell: (c) => <TitleLink session={c.row.original} /> }),
      columnHelper.accessor("project", {
        header: "Project",
        cell: (c) => <Truncated text={c.getValue() ?? "–"} className="text-muted-foreground" />,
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
      columnHelper.accessor("models", {
        header: "Models",
        cell: (c) => (
          <Truncated text={modelsText(c.getValue())} full={c.getValue().join(", ") || "No model recorded"} />
        ),
      }),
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
  const shown = visibleColumnIds(listWidth, selectedId !== undefined);
  const visible = (columnId: string) => shown.includes(columnId);

  const handleRowClick = (event: MouseEvent<HTMLTableRowElement>, id: string) => {
    // Keyboard keys (Esc, J/K) work only while focus is in the list, so a click puts focus on the row's link.
    event.currentTarget.querySelector<HTMLElement>("[data-list-item]")?.focus();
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
    <TabStopContext value={{ tabStopId, onFocusRow: setFocusedId }}>
      {/* J/K and the arrow keys move between rows only while focus is inside the table (SC 2.1.4). */}
      <table aria-label="Sessions" tabIndex={-1} className="w-full table-fixed outline-none" onKeyDown={handleListKeys}>
        <TableHeader>
          {table.getHeaderGroups().map((group) => (
            <TableRow key={group.id} className="h-8 hover:bg-transparent">
              {group.headers
                .filter((h) => visible(h.column.id))
                .map((h) => (
                  <TableHead
                    key={h.id}
                    aria-sort={ariaSort(h.column.id)}
                    style={{ width: COLUMN_WIDTH[h.column.id] }}
                    className={cn("sticky top-0 z-10 bg-background", NUMERIC_COLUMNS.has(h.column.id) && "text-right")}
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
                        "py-0",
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
