import { useQuery } from "@tanstack/react-query";
import { TriangleAlert } from "lucide-react";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import { overviewApi, useClaudeAllowance, type ClaudeStatusLineCheck } from "@/features/overview/api";

const TITLES = {
  scriptChanged: "The Claude status line script has changed",
  statusLineMissing: "Claude Code's status line is not set up",
  statusLineDifferent: "Claude Code's status line runs something else",
  settingsUnreadable: "Claude Code's settings could not be checked",
} as const satisfies Record<Exclude<ClaudeStatusLineCheck["status"], "ok" | "notInstalled">, string>;

/**
 * Shown next to the Claude allowance card only while the status line integration differs from what this version
 * installed. It stays out of sight when all is well, for a source run, and (for a missing statusLine) when the
 * allowance never worked, because then nothing has drifted: the allowance card already says how to connect it.
 */
export const StatusLineWarning = () => {
  const check = useQuery({
    queryKey: ["claude", "statusline"],
    queryFn: ({ signal }) => overviewApi.claudeStatusLine(signal),
    refetchInterval: 60_000,
  });
  const allowance = useClaudeAllowance();

  const result = check.data;
  const status = result?.status;
  if (!result || !status || status === "ok" || status === "notInstalled") return null;
  if (status === "statusLineMissing" && !["available", "stale"].includes(allowance.data?.status ?? "")) return null;

  return (
    <Alert variant="warning" role="status" aria-label="Status line check">
      <TriangleAlert aria-hidden />
      <AlertTitle className="line-clamp-none">{TITLES[status]}</AlertTitle>
      <AlertDescription>
        <p>{result.message}</p>
      </AlertDescription>
    </Alert>
  );
};
