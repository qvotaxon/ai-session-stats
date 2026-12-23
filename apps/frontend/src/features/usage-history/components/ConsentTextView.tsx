import { useId } from "react";
import { OctagonAlert, TriangleAlert } from "lucide-react";
import { Alert, AlertDescription } from "@/components/ui/alert";
import { Checkbox } from "@/components/ui/checkbox";
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "@/components/ui/collapsible";

/** One consent text as `GET /api/v1/usage-history/consent` sends it. */
export interface ConsentText {
  title: string;
  versionLabel: string;
  parts: { label: string | null; text: string }[];
  moreInformation: { heading: string; text: string }[];
}

/** What the same answer sends for the confirmation of the session folders, while one can be made. */
export interface OwnSessions {
  block: { heading: string; warning: string; confirmation: string; consequence: string; record: string };
  raised: { source: string; kind: string; reason: string }[];
}

interface ConsentTextViewProps {
  text: ConsentText;
  /** Only while a session folder is raised and can be confirmed. The caller starts with `confirmed: false`. */
  ownSessions?: OwnSessions & {
    confirmed: boolean;
    onConfirmedChange: (confirmed: boolean) => void;
    /** Set when the text was to be kept without the tick: the box then says that it must be ticked. */
    confirmRequired?: boolean;
  };
}

/** The labels of the API with the names the consent texts use. */
const CLI_NAMES: Record<string, string> = { claude: "Claude Code", copilot: "Copilot CLI" };

/** These reasons belong to the "cannot check" message: such a folder cannot be confirmed, so never beside the box. */
const CANNOT_CHECK = new Set(["not-local", "not-fully-qualified"]);

/**
 * A consent text as the server sends it, unchanged: the version, the first layer, "More information" and, for a
 * raised session folder, the own-sessions block with its one box. The title is the heading of the host, a dialog.
 */
export function ConsentTextView({ text, ownSessions }: ConsentTextViewProps) {
  return (
    <div className="space-y-3">
      <p className="text-xs text-muted-foreground">{text.versionLabel}</p>
      {text.parts.map((part) => (
        // A part has no id; its wording is unique within a text.
        <p key={part.text}>
          {part.label !== null && <span className="font-medium">{part.label}: </span>}
          {part.text}
        </p>
      ))}
      <Collapsible>
        <h3>
          <CollapsibleTrigger>More information</CollapsibleTrigger>
        </h3>
        <CollapsibleContent className="space-y-3 pt-1.5">
          {text.moreInformation.map((section) => (
            <section key={section.heading} className="space-y-1">
              <h4 className="font-medium">{section.heading}</h4>
              <p className="text-muted-foreground">{section.text}</p>
            </section>
          ))}
        </CollapsibleContent>
      </Collapsible>
      {ownSessions && <OwnSessionsBlock {...ownSessions} />}
    </div>
  );
}

function OwnSessionsBlock({
  block,
  raised,
  confirmed,
  onConfirmedChange,
  confirmRequired = false,
}: NonNullable<ConsentTextViewProps["ownSessions"]>) {
  const id = useId();
  const headingId = `${id}-heading`;
  const consequenceId = `${id}-consequence`;
  const recordId = `${id}-record`;
  const requiredId = `${id}-required`;
  const reasons = raised.filter((folder) => !CANNOT_CHECK.has(folder.kind));

  return (
    <section aria-labelledby={headingId} className="space-y-2 border-t pt-3">
      <h3 id={headingId} className="font-semibold">
        {block.heading}
      </h3>
      <Alert variant="warning" role="note">
        <TriangleAlert aria-hidden="true" />
        <AlertDescription>{block.warning}</AlertDescription>
      </Alert>
      {reasons.length > 0 && (
        <ul className="list-disc space-y-1 pl-4">
          {reasons.map((folder) => (
            <li key={`${folder.source}-${folder.kind}`}>
              {CLI_NAMES[folder.source] ?? folder.source}: {folder.reason}
            </li>
          ))}
        </ul>
      )}
      <label className="flex items-start gap-2">
        <Checkbox
          className="mt-1"
          checked={confirmed}
          onChange={(event) => onConfirmedChange(event.target.checked)}
          aria-describedby={[confirmRequired && requiredId, consequenceId, recordId].filter(Boolean).join(" ")}
          aria-invalid={confirmRequired || undefined}
        />
        <span className="font-medium">{block.confirmation}</span>
      </label>
      {confirmRequired && (
        <p id={requiredId} role="alert" className="flex items-center gap-1.5 text-destructive">
          <OctagonAlert aria-hidden="true" className="size-3.5 shrink-0" />
          Tick this box to keep your usage history.
        </p>
      )}
      <p id={consequenceId} className="text-muted-foreground">
        {block.consequence}
      </p>
      <p id={recordId} className="text-muted-foreground">
        {block.record}
      </p>
    </section>
  );
}
