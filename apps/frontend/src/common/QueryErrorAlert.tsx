import { AlertCircle } from "lucide-react";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { isUnreachable } from "@/infrastructure/api";
import { useUpdateRestartWaiting } from "@/common/updateRestart/updateRestartContext";

export const QueryErrorAlert = ({ title, error, onRetry }: { title: string; error: Error; onRetry?: () => void }) => {
  const restarting = useUpdateRestartWaiting();
  // Only a request that got no answer at all, while the user's own update restarts the server. An answer from a live
  // server, whatever its status, is a real error and keeps the red card.
  if (restarting && isUnreachable(error)) {
    return (
      <Alert role="status">
        <AlertTitle>Waiting for Session Insights to restart</AlertTitle>
        <AlertDescription>
          <p>This loads again when it is back.</p>
        </AlertDescription>
      </Alert>
    );
  }

  return (
    <Alert variant="destructive">
      <AlertCircle aria-hidden />
      <AlertTitle>{title}</AlertTitle>
      <AlertDescription>
        <p>{error.message}</p>
        {onRetry && (
          <Button type="button" variant="outline" size="sm" className="mt-2" onClick={onRetry}>
            Try again
          </Button>
        )}
      </AlertDescription>
    </Alert>
  );
};
