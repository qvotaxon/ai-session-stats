import type { LucideIcon } from "lucide-react";

/** The empty state of a card: an icon, a bold line and a fact line (docs/design-system/patterns.md). */
export const EmptyLine = ({ icon: Icon, title, fact }: { icon: LucideIcon; title: string; fact?: string }) => (
  <div className="flex items-start gap-2 py-2" data-slot="empty-line">
    <Icon aria-hidden="true" className="mt-0.5 size-4 shrink-0 text-subtle-foreground" />
    <div className="space-y-0.5">
      <p className="text-sm font-semibold">{title}</p>
      {fact && <p className="text-xs text-muted-foreground">{fact}</p>}
    </div>
  </div>
);
