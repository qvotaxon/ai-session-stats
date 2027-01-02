import { TriangleAlert } from "lucide-react";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";

const listVersions = (versions: readonly number[]): string => {
  const names = [...versions].sort((a, b) => a - b).map((version) => `v${version}`);
  const last = names.pop() ?? "";
  return names.length === 0 ? last : `${names.join(", ")} and ${last}`;
};

const wording = (reportVersions: readonly number[]) => {
  const one = { copy: "the copy saved by Copilot CLI was", still: "The copy can" };
  if (reportVersions.length === 0) {
    return { title: "A copy of this run may still be there", ended: "this run", ...one };
  }
  const names = listVersions(reportVersions);
  return reportVersions.length === 1
    ? { title: `A copy of report ${names} may still be there`, ended: `report ${names}`, ...one }
    : {
        title: `Copies of reports ${names} may still be there`,
        ended: `reports ${names}`,
        copy: "the copies saved by Copilot CLI were",
        still: "They can",
      };
};

/**
 * Shown when the copy in Copilot CLI's own history of an AI run could not be confirmed as deleted (ADR-0011).
 * `reportVersions` names the report runs it is about; without them it speaks of the one run on screen.
 */
export const SavedCopyNotice = ({
  folder,
  reportVersions = [],
}: {
  folder: "ai-session-stats-report" | "ai-session-stats-evolve";
  reportVersions?: readonly number[];
}) => {
  const { title, ended, copy, still } = wording(reportVersions);
  return (
    <Alert variant="warning" role="status">
      <TriangleAlert aria-hidden />
      <AlertTitle>{title}</AlertTitle>
      <AlertDescription>
        <p>
          When {ended} ended, Session Insights could not confirm that {copy} deleted. {still} still be there, and so can
          copies of earlier runs that did not end normally. To delete them, enter /resume in Copilot CLI and look for
          sessions in the folder {folder}.
        </p>
      </AlertDescription>
    </Alert>
  );
};
