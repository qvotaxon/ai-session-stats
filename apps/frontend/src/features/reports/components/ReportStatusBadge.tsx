import { CircleCheck, CircleSlash, Clock, Loader2, OctagonAlert } from "lucide-react";
import { Badge } from "@/components/ui/badge";
import type { ReportStatus } from "@/features/sessions/schemas";
import { cn } from "@/lib/utils";

type BadgeVariant = "neutral" | "brand" | "success" | "destructive";

const STATUS: Record<ReportStatus, { label: string; variant: BadgeVariant; icon: typeof Clock }> = {
  queued: { label: "Queued", variant: "neutral", icon: Clock },
  running: { label: "Running", variant: "brand", icon: Loader2 },
  succeeded: { label: "Report ready", variant: "success", icon: CircleCheck },
  failed: { label: "Failed", variant: "destructive", icon: OctagonAlert },
  cancelled: { label: "Cancelled", variant: "neutral", icon: CircleSlash },
};

/** `dense` is the 18 px badge for table rows (docs/design-system/components.md). */
export const ReportStatusBadge = ({ status, dense = false }: { status: ReportStatus | null; dense?: boolean }) => {
  if (status === null) return <span className="text-muted-foreground">–</span>;
  const { label, variant, icon: Icon } = STATUS[status];
  return (
    <Badge variant={variant} size={dense ? "dense" : "default"}>
      <Icon className={cn(status === "running" && "animate-spin")} aria-hidden />
      {label}
    </Badge>
  );
};
