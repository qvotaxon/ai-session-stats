import { OctagonAlert, TriangleAlert } from "lucide-react";
import { useRef, useState, type KeyboardEvent } from "react";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogTitle } from "@/components/ui/dialog";
import { TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import type { LogEntry, LogLevel } from "../parseLog";

const LEVEL_LABEL: Record<LogLevel, string> = {
  trace: "Trace",
  debug: "Debug",
  info: "Info",
  warning: "Warning",
  error: "Error",
  fatal: "Fatal",
};

// Badges inside a dense table row are 18 px high (docs/design-system/components.md, "Badge").
const DENSE_BADGE = "h-[18px] py-0 text-[11.5px]";

const LevelBadge = ({ level, dense = false }: { level: LogLevel | null; dense?: boolean }) => {
  const size = dense ? DENSE_BADGE : undefined;
  if (!level) return <span className="text-subtle-foreground">—</span>;
  if (level === "warning") {
    return (
      <Badge variant="warning" className={size}>
        <TriangleAlert aria-hidden /> {LEVEL_LABEL[level]}
      </Badge>
    );
  }
  if (level === "error" || level === "fatal") {
    return (
      <Badge variant="destructive" className={size}>
        <OctagonAlert aria-hidden /> {LEVEL_LABEL[level]}
      </Badge>
    );
  }
  return (
    <Badge variant="neutral" className={size}>
      {LEVEL_LABEL[level]}
    </Badge>
  );
};

/** "2026-11-12 09:14:03.412 +01:00" shown as "2026-11-12 09:14:03"; the detail view has the whole value. */
const shortTime = (timestamp: string | null) => (timestamp ? timestamp.slice(0, 19) : "—");

const rowButton = (row: Element | null) => row?.querySelector<HTMLButtonElement>("button[data-log-entry]") ?? null;

/**
 * One row per log entry, on a single line. The message of a row is a button that opens the whole entry in a detail
 * view, where long messages wrap; clicking anywhere in the row does the same. Only one button is in the tab order
 * (arrow keys move between rows) and focus returns to the row's button when the detail view closes.
 */
export const LogTable = ({ entries }: { entries: LogEntry[] }) => {
  const [selected, setSelected] = useState<LogEntry | null>(null);
  const [active, setActive] = useState(0);
  // A refresh can return fewer entries than the active index: clamp it so one button always stays in the tab order.
  const tabStop = Math.min(active, entries.length - 1);
  const opener = useRef<HTMLButtonElement | null>(null);

  const open = (entry: LogEntry, row: Element) => {
    opener.current = rowButton(row);
    setSelected(entry);
  };

  const moveFocus = (event: KeyboardEvent<HTMLTableRowElement>) => {
    if (event.key !== "ArrowDown" && event.key !== "ArrowUp") return;
    event.preventDefault();
    const row = event.currentTarget;
    rowButton(event.key === "ArrowDown" ? row.nextElementSibling : row.previousElementSibling)?.focus();
  };

  return (
    <>
      <div className="max-h-[65vh] overflow-auto rounded-lg border bg-card">
        <table aria-label="Application log contents" className="w-full table-fixed">
          <TableHeader>
            <TableRow className="hover:bg-transparent">
              {[
                ["Time", "w-44"],
                ["Level", "w-28"],
                ["Message", ""],
              ].map(([label, width]) => (
                <TableHead
                  key={label}
                  className={`sticky top-0 z-10 h-8 bg-background px-3 text-xs font-medium text-subtle-foreground ${width}`}
                >
                  {label}
                </TableHead>
              ))}
            </TableRow>
          </TableHeader>
          <TableBody>
            {entries.map((entry, index) => (
              <TableRow
                key={entry.index}
                onClick={(event) => open(entry, event.currentTarget)}
                onKeyDown={moveFocus}
                className="h-(--row-height) cursor-pointer hover:bg-hover has-[button:focus-visible]:bg-hover"
              >
                <TableCell className="px-3 py-0 font-mono text-[11.5px] text-muted-foreground">
                  {shortTime(entry.timestamp)}
                </TableCell>
                <TableCell className="px-3 py-0">
                  <LevelBadge level={entry.level} dense />
                </TableCell>
                <TableCell className="px-3 py-0">
                  <button
                    type="button"
                    data-log-entry
                    aria-haspopup="dialog"
                    tabIndex={index === tabStop ? 0 : -1}
                    onFocus={() => setActive(index)}
                    className="block w-full truncate rounded-sm text-left font-mono text-[11.5px] outline-none focus-visible:ring-2 focus-visible:ring-ring"
                  >
                    {entry.message}
                  </button>
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </table>
      </div>
      <Dialog open={selected !== null} onOpenChange={(isOpen) => !isOpen && setSelected(null)}>
        <DialogContent
          className="max-w-2xl"
          onCloseAutoFocus={(event) => {
            event.preventDefault();
            opener.current?.focus();
          }}
        >
          <div className="space-y-1 p-4 pb-3">
            <DialogTitle>Log entry</DialogTitle>
            <DialogDescription className="flex flex-wrap items-center gap-2 text-xs">
              {selected && <LevelBadge level={selected.level} />}
              <span className="font-mono text-[11.5px]">{selected?.timestamp ?? "No timestamp"}</span>
            </DialogDescription>
          </div>
          <pre
            tabIndex={0}
            aria-label="Log entry text"
            className="max-h-[50vh] overflow-auto border-t bg-muted p-4 font-mono text-[11.5px] break-words whitespace-pre-wrap"
          >
            {selected?.text}
          </pre>
          <div className="flex justify-end border-t p-3">
            <DialogClose asChild>
              <Button variant="outline">Close</Button>
            </DialogClose>
          </div>
        </DialogContent>
      </Dialog>
    </>
  );
};
