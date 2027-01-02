import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "@/components/ui/collapsible";
import { CLAUDE_EVOLVE_STAYS_TEXT, CLAUDE_LOADS_TEXT, CONFIGURATION_TEXT, DETAILS_TITLE } from "@/common/sendTexts";
import type { SessionSource } from "@/features/sessions/schemas";

/** The rest of what an Evolve run sends and leaves behind, one click away from the consent (#958). */
export const EvolveSendDetails = ({ cli }: { cli: SessionSource }) => (
  <Collapsible>
    <CollapsibleTrigger>{DETAILS_TITLE}</CollapsibleTrigger>
    <CollapsibleContent className="space-y-2 pt-1 text-xs text-muted-foreground">
      <p>
        {CONFIGURATION_TEXT}
        {cli === "claude" ? ` ${CLAUDE_LOADS_TEXT}` : ""}
      </p>
      {cli === "claude" && <p>{CLAUDE_EVOLVE_STAYS_TEXT}</p>}
      {cli === "copilot" && (
        <>
          <p>Hooks and plugins from your own Copilot setup can see the requests too.</p>
          <p>
            Copilot CLI saves a copy of the run. Session Insights tries to delete it afterwards, also after a timeout,
            and says so on this page when it could not confirm that. If you close, reload or leave this page during a
            run, it still tries, but you get no message when that fails. If you stop Session Insights during a run, the
            copy can stay in Copilot CLI and you get no message. Copilot&apos;s own logs and session store may keep
            parts that Session Insights cannot remove. Copies of earlier runs can still be in Copilot CLI; the user
            guide says how to delete them.
          </p>
        </>
      )}
    </CollapsibleContent>
  </Collapsible>
);
