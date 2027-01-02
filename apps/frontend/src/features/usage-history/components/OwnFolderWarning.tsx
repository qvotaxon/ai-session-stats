import { TriangleAlert } from "lucide-react";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import type { SessionSource } from "@/features/sessions/schemas";

const FOLDER_NAMES: Record<SessionSource, string> = { claude: "Claude Code", copilot: "Copilot CLI" };

/** One warning per flagged folder, named by its CLI (#958). `id` lets a control take them as its description. */
export const OwnFolderWarning = ({ id, sources }: { id: string; sources: readonly SessionSource[] }) => {
  if (sources.length === 0) return null;
  return (
    <div id={id} className="space-y-2">
      {sources.map((source) => (
        <Alert key={source} variant="warning" role="note">
          <TriangleAlert aria-hidden />
          <AlertTitle className="line-clamp-none">
            Session Insights cannot tell whether your {FOLDER_NAMES[source]} session folder is yours.
          </AlertTitle>
          <AlertDescription>
            <p>Start a run only if it holds only your own sessions.</p>
          </AlertDescription>
        </Alert>
      ))}
    </div>
  );
};
