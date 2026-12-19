"use client";

import * as React from "react";
import { ChevronRight } from "lucide-react";
import { cn } from "@/lib/utils";
import { Collapsible as CollapsiblePrimitive } from "radix-ui";

function Collapsible(props: React.ComponentProps<typeof CollapsiblePrimitive.Root>) {
  return <CollapsiblePrimitive.Root data-slot="collapsible" {...props} />;
}

/**
 * A full-width button row with a chevron that turns 90 degrees in 120 ms and stays still under reduced motion
 * (docs/design-system/components.md, "Collapsible"). Radix sets `aria-expanded` and `aria-controls`.
 */
function CollapsibleTrigger({
  className,
  children,
  ...props
}: React.ComponentProps<typeof CollapsiblePrimitive.Trigger>) {
  return (
    <CollapsiblePrimitive.Trigger
      data-slot="collapsible-trigger"
      className={cn(
        "group flex w-full items-center gap-1 rounded-md py-1 text-left text-xs font-semibold text-subtle-foreground transition-colors duration-[120ms] hover:text-foreground motion-reduce:transition-none",
        className,
      )}
      {...props}
    >
      <ChevronRight
        aria-hidden="true"
        className="size-3.5 shrink-0 transition-transform duration-[120ms] group-data-[state=open]:rotate-90 motion-reduce:transition-none"
      />
      {children}
    </CollapsiblePrimitive.Trigger>
  );
}

/** The content does not animate its height. */
function CollapsibleContent({ className, ...props }: React.ComponentProps<typeof CollapsiblePrimitive.Content>) {
  return <CollapsiblePrimitive.Content data-slot="collapsible-content" className={cn(className)} {...props} />;
}

export { Collapsible, CollapsibleContent, CollapsibleTrigger };
