import { TriangleAlert } from "lucide-react";
import { useId, useState, type ReactNode } from "react";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";

interface LostRecordNoticeProps {
  title: string;
  /** The server's sentences. */
  text: string;
  removeLabel: string;
  disabled: boolean;
  /** Why permission cannot be given now; empty when it can. */
  giveReason: string;
  restoreText: string;
  onRemove: (control: HTMLElement) => void;
  onGive: (control: HTMLElement) => void;
  /** The confirmation of the removal, while it is open. */
  children: ReactNode;
}

/** Stored data without a consent record (#711): what happened and the three choices. It stays until one is made. */
export const LostRecordNotice = ({
  title,
  text,
  removeLabel,
  disabled,
  giveReason,
  restoreText,
  onRemove,
  onGive,
  children,
}: LostRecordNoticeProps) => {
  const [showSteps, setShowSteps] = useState(false);
  const titleId = useId();
  const reasonId = useId();
  const stepsId = useId();

  return (
    <div className="px-3 py-2.5">
      <Alert variant="warning" role="note" aria-labelledby={titleId}>
        <TriangleAlert aria-hidden="true" />
        <AlertTitle id={titleId} className="line-clamp-none">
          {title}
        </AlertTitle>
        <AlertDescription className="gap-2">
          <p>{text}</p>
          <div className="flex flex-wrap gap-2">
            <Button variant="outline" size="sm" disabled={disabled} onClick={(event) => onRemove(event.currentTarget)}>
              {removeLabel}
            </Button>
            <Button
              variant="outline"
              size="sm"
              disabled={disabled || giveReason !== ""}
              aria-describedby={giveReason ? reasonId : undefined}
              onClick={(event) => onGive(event.currentTarget)}
            >
              Give permission again
            </Button>
            <Button
              variant="outline"
              size="sm"
              aria-expanded={showSteps}
              aria-controls={showSteps ? stepsId : undefined}
              onClick={() => setShowSteps((shown) => !shown)}
            >
              Restore the file
            </Button>
          </div>
          {giveReason && <p id={reasonId}>{giveReason}</p>}
          {children}
          {showSteps && (
            <p id={stepsId} className="break-words text-foreground">
              {restoreText}
            </p>
          )}
        </AlertDescription>
      </Alert>
    </div>
  );
};
