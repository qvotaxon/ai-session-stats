import { Button } from "@/components/ui/button";
import { showToast } from "@/common/toast";
import { useExportUsageHistory } from "../useUsageHistoryActions";
import { ConsentPromptProblem } from "./ConsentPromptProblem";

/** The copy of everything stored (#555). It is always there: the export works in every state. */
export function ExportHistoryRow() {
  const { mutate, isPending, error } = useExportUsageHistory();

  const exportCopy = () =>
    mutate(undefined, {
      onSuccess: (outcome) => {
        if (outcome !== "cancelled") {
          showToast("success", outcome === "saved" ? "The copy is saved." : "The copy is downloaded.");
        }
      },
    });

  return (
    <div className="space-y-2 px-3 py-2.5">
      <div className="flex items-center justify-between gap-4">
        <div className="min-w-0">
          <p className="font-medium">Export usage history</p>
          <p id="usage-history-export-description" className="max-w-xl text-xs text-muted-foreground">
            Saves a copy of everything stored as a JSON file. A saved file is a copy that Session Insights cannot
            protect.
          </p>
        </div>
        <Button
          variant="outline"
          className="shrink-0"
          aria-describedby="usage-history-export-description"
          state={isPending ? "busy" : "idle"}
          onClick={exportCopy}
        >
          Export
        </Button>
      </div>
      {error && (
        <ConsentPromptProblem
          problem={{ kind: "failed", action: "withdraw", message: error.message }}
          busy={isPending}
          onTryAgain={exportCopy}
        />
      )}
    </div>
  );
}
