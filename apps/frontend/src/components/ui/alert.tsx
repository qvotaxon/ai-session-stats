import * as React from "react";
import { cva, type VariantProps } from "class-variance-authority";
import { cn } from "@/lib/utils";

/**
 * Alert banner (docs/design-system/components.md, "Alert banner"): a 20 px icon, one bold sentence, one plain sentence
 * of context. The icon takes the variant's on-soft colour; the text stays `--foreground`.
 */
const alertVariants = cva(
  "relative grid w-full grid-cols-[0_1fr] items-start gap-y-0.5 rounded-lg border px-4 py-3 text-sm has-[>svg]:grid-cols-[calc(var(--spacing)*5)_1fr] has-[>svg]:gap-x-3 [&>svg]:size-5 [&>svg]:shrink-0 [&>svg]:text-current",
  {
    variants: {
      variant: {
        default: "bg-card text-card-foreground",
        info: "border-transparent bg-brand-soft text-brand-on-soft [&_[data-slot=alert-description]]:text-foreground [&_[data-slot=alert-title]]:text-foreground",
        success:
          "border-transparent bg-success-soft text-success-on-soft [&_[data-slot=alert-description]]:text-foreground [&_[data-slot=alert-title]]:text-foreground",
        warning:
          "border-transparent bg-warning-soft text-warning-on-soft [&_[data-slot=alert-description]]:text-foreground [&_[data-slot=alert-title]]:text-foreground",
        destructive:
          "border-transparent bg-destructive-soft text-destructive-on-soft [&_[data-slot=alert-description]]:text-foreground [&_[data-slot=alert-title]]:text-foreground",
      },
    },
    defaultVariants: {
      variant: "default",
    },
  },
);

function Alert({
  className,
  variant = "default",
  ...props
}: React.ComponentProps<"div"> & VariantProps<typeof alertVariants>) {
  return (
    <div
      data-slot="alert"
      data-variant={variant}
      role="alert"
      className={cn(alertVariants({ variant }), className)}
      {...props}
    />
  );
}

function AlertTitle({ className, ...props }: React.ComponentProps<"div">) {
  return (
    <div
      data-slot="alert-title"
      className={cn("col-start-2 line-clamp-1 min-h-4 font-semibold tracking-tight", className)}
      {...props}
    />
  );
}

function AlertDescription({ className, ...props }: React.ComponentProps<"div">) {
  return (
    <div
      data-slot="alert-description"
      className={cn(
        "col-start-2 grid justify-items-start gap-1 text-sm text-muted-foreground [&_p]:leading-relaxed",
        className,
      )}
      {...props}
    />
  );
}

export { Alert, AlertTitle, AlertDescription };
