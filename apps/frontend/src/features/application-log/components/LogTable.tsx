import { OctagonAlert, TriangleAlert } from "lucide-react";
import { useState, type KeyboardEvent } from "react";
import { Badge } from "@/components/ui/badge";
import { Dialog, DialogContent, DialogDescription, DialogTitle } from "@/components/ui/dialog";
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

const LevelBadge = ({ level }: { level: LogLevel | null }) => {
  if (!level) return <span className="text-subtle-foreground">—</span>;
  if (level === "warning") {
    return (
      <Badge variant="warning">
        <TriangleAlert aria-hidden /> {LEVEL_LABEL[level]}
      </Badge>
    );
  }
  if (level === "error" || level === "fatal") {
    return (
      <Badge variant="destructive">
        <OctagonAlert aria-hidden /> {LEVEL_LABEL[level]}
      </Badge>
    );
  }
  return <Badge variant="neutral">{LEVEL_LABEL[level]}</Badge>;
};

/** "2026-11-12 09:14:03.412 +01:00" shown as "2026-11-12 09:14:03"; the detail view has the whole value. */
const shortTime = (timestamp: string | null) => (timestamp ? timestamp.slice(0, 19) : "—");

/** One row per log entry, on a single line. The whole entry opens in a detail view, where long messages wrap. */
export const LogTable = ({ entries }: { entries: LogEntry[] }) => {
  const [selected, setSelected] = useState<LogEntry | null>(null);

  const moveFocus = (event: KeyboardEvent<HTMLTableRowElement>, entry: LogEntry) => {
    if (event.key === "Enter" || event.key === " ") {
      event.preventDefault();
      setSelected(entry);
    } else if (event.key === "ArrowDown" || event.key === "ArrowUp") {
      event.preventDefault();
      const sibling =
        event.key === "ArrowDown" ? event.currentTarget.nextElementSibling : event.currentTarget.previousElementSibling;
      if (sibling instanceof HTMLElement) sibling.focus();
    }
  };

  return (
    <>
      <div className="max-h-[65vh] overflow-auto rounded-lg border bg-card">
        <table aria-label="Application log contents" className="w-full table-fixed text-[13px]">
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
            {entries.map((entry) => (
              <TableRow
                key={entry.index}
                tabIndex={0}
                onClick={() => setSelected(entry)}
                onKeyDown={(event) => moveFocus(event, entry)}
                className="h-(--row-height) cursor-pointer hover:bg-hover focus-visible:bg-hover focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-ring"
              >
                <TableCell className="px-3 font-mono text-[11.5px] text-muted-foreground">
                  {shortTime(entry.timestamp)}
                </TableCell>
                <TableCell className="px-3">
                  <LevelBadge level={entry.level} />
                </TableCell>
                <TableCell className="truncate px-3 font-mono text-[11.5px]">{entry.message}</TableCell>
              </TableRow>
            ))}
          </TableBody>
        </table>
      </div>
      <Dialog open={selected !== null} onOpenChange={(open) => !open && setSelected(null)}>
        <DialogContent className="max-w-2xl">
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
        </DialogContent>
      </Dialog>
    </>
  );
};
