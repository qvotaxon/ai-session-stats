import { Link } from "@tanstack/react-router";
import { TriangleAlert } from "lucide-react";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { useUsageHistoryConsent } from "../api";

/**
 * Home's warning while storing usage history is paused (#555). The words are the server's, and the one action links to
 * the Settings card, where the user chooses what to do. Nothing is shown without an answer; a failed later read keeps
 * the last one.
 */
export const UsageHistoryPausedBanner = () => {
  const { data } = useUsageHistoryConsent();
  const banner = data?.ownSessions.paused ? data.ownSessions.banner : null;
  if (!banner) return null;
  return (
    <Alert variant="warning" role="status" aria-label="Usage history" className="flex items-center gap-3">
      <TriangleAlert aria-hidden />
      <div className="min-w-0 flex-1 space-y-0.5">
        <AlertTitle>{banner.title}</AlertTitle>
        <AlertDescription>
          <p>{banner.context}</p>
        </AlertDescription>
      </div>
      <Button asChild variant="outline" size="sm">
        <Link to="/settings" hash="usage-history">
          Open Settings
        </Link>
      </Button>
    </Alert>
  );
};
