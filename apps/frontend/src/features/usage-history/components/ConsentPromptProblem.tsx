import { OctagonAlert, TriangleAlert } from "lucide-react";
import { Alert, AlertDescription } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import type { ConsentProblem } from "../useConsentPrompt";

interface ConsentPromptProblemProps {
  problem: ConsentProblem;
  busy: boolean;
  onTryAgain: () => void;
}

/** Why the answer was not saved, above the buttons of the consent prompt. "Try again" only after a failed save. */
export function ConsentPromptProblem({ problem, busy, onTryAgain }: ConsentPromptProblemProps) {
  const failed = problem.kind === "failed";
  const messages = problem.kind === "stop" ? problem.messages : [problem.message];

  return (
    <Alert variant={failed ? "destructive" : "warning"}>
      {failed ? <OctagonAlert aria-hidden="true" /> : <TriangleAlert aria-hidden="true" />}
      <AlertDescription>
        {messages.map((message) => (
          <p key={message}>{message}</p>
        ))}
        {failed && (
          <Button variant="outline" size="sm" className="mt-1 text-foreground" disabled={busy} onClick={onTryAgain}>
            Try again
          </Button>
        )}
      </AlertDescription>
    </Alert>
  );
}
