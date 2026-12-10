import { useId, type ReactNode } from "react";
import { Card } from "@/components/ui/card";

/** A card of settings rows (docs/design-system/components.md, "Settings row"). */
export const SettingsCard = ({ title, children }: { title: string; children: ReactNode }) => {
  const titleId = useId();
  return (
    <Card role="region" aria-labelledby={titleId} className="gap-0 rounded-lg py-0 shadow-none">
      <h2 id={titleId} className="border-b px-3 py-2.5 text-[13px] leading-none font-semibold">
        {title}
      </h2>
      <div className="divide-y">{children}</div>
    </Card>
  );
};

interface SettingsRowProps {
  /** Id of the control: the title labels it and the description describes it. Leave it out for a row that holds a link. */
  controlId?: string;
  title: string;
  /** One or two sentences that say what changes and what does not. */
  description: ReactNode;
  children: ReactNode;
}

export const SettingsRow = ({ controlId, title, description, children }: SettingsRowProps) => (
  <div className="flex items-center justify-between gap-4 px-3 py-2.5">
    <div className="min-w-0">
      {controlId ? (
        <label htmlFor={controlId} className="text-[13px] font-medium">
          {title}
        </label>
      ) : (
        <p className="text-[13px] font-medium">{title}</p>
      )}
      <p id={controlId ? `${controlId}-description` : undefined} className="max-w-xl text-xs text-muted-foreground">
        {description}
      </p>
    </div>
    <div className="shrink-0">{children}</div>
  </div>
);
