import { Link } from "@tanstack/react-router";
import { TriangleAlert } from "lucide-react";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { useUsageHistoryConsent } from "../api";
import { keptRecordNotice, lostRecordNotice } from "../cardRules";

/**
 * Home's warning while stored data has no consent record (#711): what happened, in the server's first two sentences,
 * and a link to the Settings card with the choices.
 */
export const LostRecordBanner = () => {
  const { data } = useUsageHistoryConsent();
  const shown = lostRecordNotice(data) ?? keptRecordNotice(data);
  if (!shown) return null;
  const sentences = shown.text.split(". ");
  const happened = sentences.length > 2 ? `${sentences.slice(0, 2).join(". ")}.` : shown.text;
  return (
    <Alert variant="warning" role="status" aria-label="Stored data" className="flex items-center gap-3">
      <TriangleAlert aria-hidden />
      <div className="min-w-0 flex-1 space-y-0.5">
        <AlertTitle className="line-clamp-none">{shown.title}</AlertTitle>
        <AlertDescription>
          <p>{happened}</p>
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
