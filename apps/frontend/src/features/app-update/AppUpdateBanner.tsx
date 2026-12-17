import { Link } from "@tanstack/react-router";
import { Info } from "lucide-react";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { useAppUpdate } from "./hooks";

/** Home's banner while a newer Session Insights is available; it links to the Version row in Settings (criterion 2). */
export const AppUpdateBanner = () => {
  const { data } = useAppUpdate();
  if (!data?.available || !data.latestTag) return null;
  return (
    <Alert variant="info" role="status" aria-label="Application update" className="flex items-center gap-3">
      <Info aria-hidden />
      <div className="min-w-0 flex-1 space-y-0.5">
        <AlertTitle>Session Insights {data.latestTag} is available</AlertTitle>
        <AlertDescription>
          <p>You have {data.currentVersion}. Updating stops Session Insights for a few minutes.</p>
        </AlertDescription>
      </div>
      <Button asChild variant="outline" size="sm">
        <Link to="/settings" hash="version">
          Go to Version
        </Link>
      </Button>
    </Alert>
  );
};
