import { describe, expect, it } from "vitest";
import { parseLog } from "./parseLog";

describe("parseLog", () => {
  it("reads the timestamp, level and message of Serilog entries", () => {
    const [entry] = parseLog("2026-11-12 09:14:03.412 +01:00 [ERR] Session indexing failed");

    expect(entry).toMatchObject({
      timestamp: "2026-11-12 09:14:03.412 +01:00",
      level: "error",
      message: "Session indexing failed",
    });
  });

  it("keeps a stack trace with the entry it belongs to", () => {
    const entries = parseLog(
      [
        "2026-11-12 09:14:03.412 +01:00 [ERR] Session indexing failed",
        "System.IO.IOException: The file is in use.",
        "   at Example.Read()",
        "2026-11-12 09:14:04.001 +01:00 [INF] Indexing finished",
        "",
      ].join("\r\n"),
    );

    expect(entries).toHaveLength(2);
    expect(entries[0].message).toBe("Session indexing failed");
    expect(entries[0].text).toBe(
      "2026-11-12 09:14:03.412 +01:00 [ERR] Session indexing failed\nSystem.IO.IOException: The file is in use.\n   at Example.Read()",
    );
    expect(entries[1]).toMatchObject({ index: 1, level: "info", message: "Indexing finished" });
  });

  it("accepts an entry without a timestamp and text before the first entry", () => {
    const entries = parseLog("left over from an earlier line\n[WRN] Could not load the settings file");

    expect(entries[0]).toMatchObject({ timestamp: null, level: null, message: "left over from an earlier line" });
    expect(entries[1]).toMatchObject({
      timestamp: null,
      level: "warning",
      message: "Could not load the settings file",
    });
  });

  it("returns no entries for an empty log", () => {
    expect(parseLog("")).toEqual([]);
    expect(parseLog("\n\n")).toEqual([]);
  });
});
