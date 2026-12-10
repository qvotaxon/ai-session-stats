import type { ReactNode } from "react";

interface PageHeaderProps {
  title: string;
  /** One plain sentence on what the page is for. */
  description: ReactNode;
  /** Page actions, shown on the right. */
  actions?: ReactNode;
}

/** The header of a page (docs/design-system/patterns.md, "Page anatomy"): one title, one sentence, the page actions. */
export const PageHeader = ({ title, description, actions }: PageHeaderProps) => (
  <header className="flex flex-wrap items-start justify-between gap-3">
    <div className="min-w-0 space-y-1">
      <h1 className="text-[18px] leading-tight font-semibold tracking-[-0.01em]">{title}</h1>
      <p className="max-w-3xl text-[13px] text-muted-foreground">{description}</p>
    </div>
    {actions && <div className="flex gap-2">{actions}</div>}
  </header>
);
