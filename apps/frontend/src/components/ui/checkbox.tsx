import * as React from "react";
import { cn } from "@/lib/utils";

/**
 * A native checkbox with the primary accent (docs/design-system/components.md, "Checkbox"). It keeps the browser's
 * keyboard behaviour and the global focus ring. Put it in a `label` with its text.
 */
export function Checkbox({ className, ...props }: Omit<React.ComponentProps<"input">, "type">) {
  return <input data-slot="checkbox" type="checkbox" className={cn("shrink-0 accent-primary", className)} {...props} />;
}
