import { ChevronDown, Terminal } from "lucide-react";
import { QueryErrorAlert } from "@/common/QueryErrorAlert";
import { Button } from "@/components/ui/button";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuLabel,
  DropdownMenuRadioGroup,
  DropdownMenuRadioItem,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip";
import { useSetTerminal, useSettings } from "@/features/settings/hooks/useSettings";
import { useContinueButton } from "../hooks/useContinueButton";
import { ActiveSessionDialog } from "./ActiveSessionDialog";

interface ContinueButtonProps {
  sessionId: string;
  canContinue: boolean;
}

export const ContinueButton = ({ sessionId, canContinue }: ContinueButtonProps) => {
  const { forceContinue, failure, failureTitle, confirmOpen, setConfirmOpen, state, start } = useContinueButton(
    sessionId,
    "cli",
  );
  const settings = useSettings();
  const setTerminal = useSetTerminal();

  const button = (
    <div className="inline-flex rounded-md shadow-xs">
      <Button
        size="sm"
        className="rounded-r-none"
        state={state}
        icon={<Terminal aria-hidden />}
        disabled={!canContinue || setTerminal.isPending}
        onClick={start}
      >
        Continue in CLI
      </Button>
      <DropdownMenu>
        <DropdownMenuTrigger asChild>
          <Button
            size="icon-sm"
            className="rounded-l-none border-l border-primary-foreground/30"
            aria-label="Choose terminal"
            disabled={!settings.data || setTerminal.isPending}
          >
            <ChevronDown aria-hidden />
          </Button>
        </DropdownMenuTrigger>
        <DropdownMenuContent align="end">
          <DropdownMenuLabel>Open in</DropdownMenuLabel>
          <DropdownMenuSeparator />
          <DropdownMenuRadioGroup value={settings.data?.terminal} onValueChange={(value) => setTerminal.mutate(value)}>
            {settings.data?.terminals.map((option) => (
              <DropdownMenuRadioItem
                key={option.id}
                value={option.id}
                disabled={!option.available || setTerminal.isPending}
              >
                {option.label}
              </DropdownMenuRadioItem>
            ))}
          </DropdownMenuRadioGroup>
        </DropdownMenuContent>
      </DropdownMenu>
    </div>
  );

  return (
    <>
      {canContinue ? (
        button
      ) : (
        <Tooltip>
          <TooltipTrigger asChild>
            <span tabIndex={0}>{button}</span>
          </TooltipTrigger>
          <TooltipContent>The session's working folder no longer exists.</TooltipContent>
        </Tooltip>
      )}

      {failure && (
        <div className="w-full">
          <QueryErrorAlert title={failureTitle} error={failure} onRetry={start} />
        </div>
      )}

      <ActiveSessionDialog open={confirmOpen} onOpenChange={setConfirmOpen} onConfirm={forceContinue} />
    </>
  );
};
