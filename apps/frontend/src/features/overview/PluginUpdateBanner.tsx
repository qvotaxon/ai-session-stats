import { Link } from "@tanstack/react-router";
import { Info } from "lucide-react";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { useHarnessUpdates } from "./api";

const SOURCE_NAMES = { claude: "Claude", copilot: "Copilot" } as const;

/** Home's banner area: shown only while a plugin update is available, and gone when it is installed. */
export const PluginUpdateBanner = () => {
  const updates = useHarnessUpdates();
  const available = (updates.data ?? []).filter((state) => state.available);
  if (available.length === 0) return null;
  return (
    <Alert variant="info" role="status" aria-label="Plugin updates" className="flex items-center gap-3">
      <Info aria-hidden />
      <div className="min-w-0 flex-1 space-y-0.5">
        <AlertTitle>
          {available.length === 1
            ? "An MSDC harness update is available"
            : `${available.length} MSDC harness updates are available`}
        </AlertTitle>
        <AlertDescription>
          <p>
            {available
              .map((state) => [SOURCE_NAMES[state.source], state.latestVersion].filter(Boolean).join(" "))
              .join(", ")}
            . Restart the CLI after updating.
          </p>
        </AlertDescription>
      </div>
      <Button asChild variant="outline" size="sm">
        <Link to="/harness">Open MSDC harness</Link>
      </Button>
    </Alert>
  );
};
