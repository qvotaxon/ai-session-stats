import { Monitor } from "lucide-react";
import { QueryErrorAlert } from "@/common/QueryErrorAlert";
import { Button } from "@/components/ui/button";
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip";
import { useContinueButton } from "../hooks/useContinueButton";
import { ActiveSessionDialog } from "./ActiveSessionDialog";

interface OpenInDesktopButtonProps {
  sessionId: string;
  canContinue: boolean;
}

/** Opens a Claude Code session in the Claude desktop app. Copilot sessions have no such app, so the page leaves it out. */
export const OpenInDesktopButton = ({ sessionId, canContinue }: OpenInDesktopButtonProps) => {
  const { forceContinue, failure, failureTitle, confirmOpen, setConfirmOpen, state, start } = useContinueButton(
    sessionId,
    "desktop",
  );

  const button = (
    <Button
      variant="outline"
      size="sm"
      state={state}
      icon={<Monitor aria-hidden />}
      disabled={!canContinue}
      onClick={start}
    >
      Open in Desktop
    </Button>
  );

  return (
    <>
      <Tooltip>
        <TooltipTrigger asChild>{canContinue ? button : <span tabIndex={0}>{button}</span>}</TooltipTrigger>
        <TooltipContent>
          {canContinue
            ? "Continue this session in the Claude desktop app"
            : "The session's working folder no longer exists."}
        </TooltipContent>
      </Tooltip>

      {failure && (
        <div className="w-full">
          <QueryErrorAlert title={failureTitle} error={failure} onRetry={start} />
        </div>
      )}

      <ActiveSessionDialog open={confirmOpen} onOpenChange={setConfirmOpen} onConfirm={forceContinue} />
    </>
  );
};
