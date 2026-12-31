import { TriangleAlert } from "lucide-react";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";

/** Shown with an AI run whose copy in Copilot CLI's own history could not be confirmed as deleted (ADR-0011). */
export const SavedCopyNotice = ({ folder }: { folder: "ai-session-stats-report" | "ai-session-stats-evolve" }) => (
  <Alert variant="warning" role="status">
    <TriangleAlert aria-hidden />
    <AlertTitle>A copy of this run may still be there</AlertTitle>
    <AlertDescription>
      <p>
        When this run ended, Session Insights could not confirm that the copy saved by Copilot CLI was deleted. The copy
        can still be there, and so can copies of earlier runs that did not end normally. To delete them, enter /resume
        in Copilot CLI and look for sessions in the folder {folder}.
      </p>
    </AlertDescription>
  </Alert>
);
