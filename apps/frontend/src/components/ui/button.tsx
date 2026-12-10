import * as React from "react";
import { cva, type VariantProps } from "class-variance-authority";
import { Check, Loader2 } from "lucide-react";
import { cn } from "@/lib/utils";
import { Slot } from "radix-ui";

const buttonVariants = cva(
  "inline-flex shrink-0 items-center justify-center gap-2 rounded-md text-sm font-medium whitespace-nowrap transition-all outline-none active:scale-[0.965] focus-visible:border-ring focus-visible:ring-[3px] focus-visible:ring-ring/50 disabled:pointer-events-none disabled:opacity-50 aria-invalid:border-destructive aria-invalid:ring-destructive/20 dark:aria-invalid:ring-destructive/40 [&_svg]:pointer-events-none [&_svg]:shrink-0 [&_svg:not([class*='size-'])]:size-4",
  {
    variants: {
      variant: {
        default: "bg-primary text-primary-foreground hover:bg-primary/90",
        destructive:
          "border border-border-strong bg-card text-destructive hover:bg-muted focus-visible:ring-destructive/20 dark:focus-visible:ring-destructive/40",
        outline: "border border-border-strong bg-card hover:bg-muted",
        secondary: "bg-secondary text-secondary-foreground hover:bg-secondary/80",
        ghost: "hover:bg-accent hover:text-accent-foreground dark:hover:bg-accent/50",
        link: "text-primary underline-offset-4 hover:underline",
      },
      size: {
        default: "h-(--control-height) px-4 has-[>svg]:px-3",
        xs: "h-6 gap-1 rounded-md px-2 text-xs has-[>svg]:px-1.5 [&_svg:not([class*='size-'])]:size-3",
        sm: "h-7 gap-1.5 rounded-md px-3 has-[>svg]:px-2.5",
        lg: "h-9 rounded-md px-6 has-[>svg]:px-4",
        icon: "size-(--control-height)",
        "icon-xs": "size-6 rounded-md [&_svg:not([class*='size-'])]:size-3",
        "icon-sm": "size-7",
        "icon-lg": "size-9",
      },
    },
    defaultVariants: {
      variant: "default",
      size: "default",
    },
  },
);

/** The press states of a button that runs a task (docs/design-system/components.md, Button). */
type ButtonState = "idle" | "busy" | "done" | "failed";

const doneClass = (variant: string) =>
  variant === "default"
    ? "bg-success-fill text-success-fill-foreground hover:bg-success-fill"
    : "border-transparent bg-success-soft text-success-on-soft hover:bg-success-soft";

const stateClass = (state: ButtonState, variant: string) =>
  state === "done"
    ? cn(doneClass(variant), "si-pulse")
    : state === "failed"
      ? "si-shake border-transparent bg-destructive-soft text-destructive-on-soft hover:bg-destructive-soft"
      : undefined;

function Button({
  className,
  variant = "default",
  size = "default",
  asChild = false,
  state = "idle",
  icon,
  onClick,
  children,
  ...props
}: React.ComponentProps<"button"> &
  VariantProps<typeof buttonVariants> & {
    asChild?: boolean;
    /** Busy shows a spinner, ignores clicks and keeps the width; done and failed tint the button. */
    state?: ButtonState;
    /** The icon at rest; busy, done and failed replace it. Not used with `asChild`. */
    icon?: React.ReactNode;
  }) {
  const Comp = asChild ? Slot.Root : "button";
  const slot =
    state === "busy" ? (
      <Loader2 className="animate-spin" aria-hidden />
    ) : state === "done" ? (
      <Check className="si-check" aria-hidden />
    ) : (
      icon
    );

  return (
    <Comp
      data-slot="button"
      data-variant={variant}
      data-size={size}
      data-state={state === "idle" ? undefined : state}
      aria-busy={state === "busy" ? true : undefined}
      className={cn(buttonVariants({ variant, size, className: [stateClass(state, variant ?? "default"), className] }))}
      onClick={state === "busy" ? (event) => event.preventDefault() : onClick}
      {...props}
    >
      {asChild ? (
        children
      ) : (
        <>
          {slot}
          {children}
        </>
      )}
    </Comp>
  );
}

export { Button };
