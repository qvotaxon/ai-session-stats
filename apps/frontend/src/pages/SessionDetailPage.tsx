import { useParams } from "@tanstack/react-router";
import { SearchX } from "lucide-react";
import { QueryErrorAlert } from "@/common/QueryErrorAlert";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { isApiError } from "@/infrastructure/api";
import { SessionDetailView } from "@/features/sessions/components/SessionDetailView";
import { useSessionDetail } from "@/features/sessions/hooks/useSessions";
import { useSessionPanel } from "@/features/sessions/sessionPanelContext";

/** The content of the side panel on the sessions page (the list route renders this route as its child). */
const SessionDetailPage = () => {
  const { sessionId } = useParams({ from: "/sessions/$sessionId" });
  const query = useSessionDetail(sessionId);
  const { close } = useSessionPanel();

  if (query.isPending) {
    return (
      <div className="space-y-3 p-3" role="status" aria-label="Loading session">
        <Skeleton className="h-5 w-2/3" />
        <Skeleton className="h-3 w-1/2" />
        <Skeleton className="h-16 w-full" />
        <Skeleton className="h-40 w-full" />
      </div>
    );
  }
  if (query.isError) {
    return isApiError(query.error, 404) ? (
      <div className="flex flex-col items-center gap-2 p-8 text-center">
        <SearchX className="size-5 text-subtle-foreground" aria-hidden />
        <h2 className="font-semibold">Session not found</h2>
        <p className="max-w-sm text-xs text-muted-foreground">
          This session does not exist, or it is no longer available.
        </p>
        <Button variant="outline" className="mt-1" onClick={close}>
          Back to sessions
        </Button>
      </div>
    ) : (
      <div className="p-3">
        <QueryErrorAlert title="Could not load the session" error={query.error} onRetry={() => void query.refetch()} />
      </div>
    );
  }
  // Keyed per session: a cached one renders without the skeleton, and would otherwise keep the last one's button state.
  return <SessionDetailView key={query.data.id} session={query.data} />;
};

export default SessionDetailPage;
