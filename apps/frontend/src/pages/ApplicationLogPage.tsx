import { useMemo, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { Copy, FileText, Info, RefreshCw } from "lucide-react";
import { QueryErrorAlert } from "@/common/QueryErrorAlert";
import { PageHeader } from "@/components/layout/PageHeader";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { LogTable } from "@/features/application-log/components/LogTable";
import { logsApi } from "@/features/application-log/api/logsApi";
import { parseLog } from "@/features/application-log/parseLog";

const ApplicationLogPage = () => {
  const [copyStatus, setCopyStatus] = useState("");
  const query = useQuery({
    queryKey: ["application-log"],
    queryFn: ({ signal }) => logsApi.get(signal),
    staleTime: 0,
    gcTime: 0,
  });
  const content = query.data?.content;
  const entries = useMemo(() => parseLog(content ?? ""), [content]);

  const copy = async () => {
    try {
      await navigator.clipboard.writeText(content ?? "");
      setCopyStatus("Log copied.");
    } catch {
      setCopyStatus(
        "Could not copy the log. The browser refused access to the clipboard. Open an entry and copy its text from there, or try again.",
      );
    }
  };

  return (
    <div className="space-y-3">
      <PageHeader
        title="Application log"
        description="Backend diagnostics, including API, session indexing and report failures, from the latest log file. Logs may contain local paths and session identifiers. Review them before sharing."
        actions={
          <>
            <Button variant="outline" disabled={!content} onClick={() => void copy()}>
              <Copy aria-hidden /> Copy log
            </Button>
            <Button
              variant="outline"
              disabled={query.isFetching}
              onClick={() => {
                setCopyStatus("");
                void query.refetch();
              }}
            >
              <RefreshCw aria-hidden /> Refresh
            </Button>
          </>
        }
      />
      {copyStatus && <p role="status">{copyStatus}</p>}
      {query.isPending && <Skeleton className="h-64 w-full" role="status" aria-label="Loading application log" />}
      {query.isError && (
        <QueryErrorAlert
          title="Could not load the application log"
          error={query.error}
          onRetry={() => void query.refetch()}
        />
      )}
      {query.data && (
        <>
          <div className="space-y-1 text-xs text-muted-foreground">
            {query.data.fileName && (
              <p className="font-mono text-[length:var(--font-size-code)]">{query.data.fileName}</p>
            )}
            {query.data.truncated && (
              <p className="flex items-center gap-1.5">
                <Info className="size-3.5" aria-hidden />
                Showing only the last 256 KiB of the latest log file; the partial first line is omitted.
              </p>
            )}
          </div>
          {entries.length > 0 ? (
            <LogTable entries={entries} />
          ) : (
            <div className="flex flex-col items-center gap-1 rounded-lg border bg-card p-8 text-center">
              <FileText className="size-5 text-subtle-foreground" aria-hidden />
              <p className="font-semibold">No application log entries available.</p>
              <p className="text-xs text-muted-foreground">Entries appear here once the backend writes to its log.</p>
            </div>
          )}
        </>
      )}
    </div>
  );
};

export default ApplicationLogPage;
