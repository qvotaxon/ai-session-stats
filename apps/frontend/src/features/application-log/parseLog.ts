export type LogLevel = "trace" | "debug" | "info" | "warning" | "error" | "fatal";

export interface LogEntry {
  /** Position in the file, so rows have a stable key. */
  index: number;
  /** The timestamp as written in the log, or null when the entry has none. */
  timestamp: string | null;
  level: LogLevel | null;
  /** The first line of the entry. */
  message: string;
  /** The whole entry: the first line, then continuation lines such as a stack trace. */
  text: string;
}

const LEVELS: Record<string, LogLevel> = {
  VRB: "trace",
  DBG: "debug",
  INF: "info",
  WRN: "warning",
  ERR: "error",
  FTL: "fatal",
};

// Serilog's default file layout: "2026-11-12 09:14:03.412 +01:00 [ERR] message". The timestamp is optional so a
// bare "[ERR] message" line still starts an entry; any other line continues the entry before it.
const ENTRY_START =
  /^(?:(\d{4}-\d{2}-\d{2}[ T]\d{2}:\d{2}:\d{2}(?:\.\d+)?(?: ?(?:Z|[+-]\d{2}:\d{2}))?) )?\[(VRB|DBG|INF|WRN|ERR|FTL)\] ?(.*)$/;

/** Splits the text of a Serilog file into entries, in file order. Reads only what the log endpoint already returns. */
export const parseLog = (content: string): LogEntry[] => {
  const entries: LogEntry[] = [];
  let lines: string[] = [];
  let current: Omit<LogEntry, "text" | "index"> | null = null;

  const flush = () => {
    if (current) entries.push({ ...current, index: entries.length, text: lines.join("\n") });
    lines = [];
  };

  for (const line of content.split(/\r?\n/)) {
    const start = ENTRY_START.exec(line);
    if (start) {
      flush();
      current = { timestamp: start[1] ?? null, level: LEVELS[start[2]] ?? null, message: start[3] };
      lines = [line];
    } else if (current) {
      lines.push(line);
    } else if (line.trim() !== "") {
      current = { timestamp: null, level: null, message: line };
      lines = [line];
    }
  }
  flush();

  return entries.map((entry) => ({ ...entry, text: entry.text.replace(/\s+$/, "") }));
};
