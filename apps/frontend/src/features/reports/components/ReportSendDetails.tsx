import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "@/components/ui/collapsible";
import { CLAUDE_LOADS_TEXT, CLAUDE_REPORT_STAYS_TEXT, CONFIGURATION_TEXT, DETAILS_TITLE } from "@/common/sendTexts";
import type { SessionSource } from "@/features/sessions/schemas";

/** The rest of what a report run sends and leaves behind, one click away from its button (#958). */
export const ReportSendDetails = ({ source }: { source: SessionSource }) => (
  <Collapsible>
    <CollapsibleTrigger>{DETAILS_TITLE}</CollapsibleTrigger>
    <CollapsibleContent className="space-y-2 pt-1 text-sm text-muted-foreground">
      {source === "copilot" && (
        <p>
          The digest holds the title, project folder name, times, models, token counts, names and counts of tools,
          hooks, subagents and skills, code change counts, premium requests, recap, and up to 60 of your newest prompts
          (the first 1,000 characters of each). Hooks and plugins from your own Copilot setup can see it too.
        </p>
      )}
      <p>
        {CONFIGURATION_TEXT}
        {source === "claude" ? ` ${CLAUDE_LOADS_TEXT}` : ""}
      </p>
      {source === "claude" && <p>{CLAUDE_REPORT_STAYS_TEXT}</p>}
      {source === "copilot" && (
        <p>
          Copilot CLI saves a copy of the run. Session Insights tries to delete it afterwards, also after a cancel or a
          timeout. When it could not confirm that, or when it was stopped during the run, this card says so and names
          the report version. Copilot&apos;s own logs and session store may keep parts that Session Insights cannot
          remove. Copies of earlier runs can still be in Copilot CLI; the user guide says how to delete them.
        </p>
      )}
      <p>
        The report is saved in the &quot;reports&quot; folder of your data folder and can quote the session. It stays
        there until you delete it or uninstall. To delete it, remove the folder with this session&apos;s ID; it holds
        every version. Then restart Session Insights; until then the report stays in the list.
      </p>
    </CollapsibleContent>
  </Collapsible>
);
