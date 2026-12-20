import * as React from "react";
import { cn } from "@/lib/utils";
import { ToggleGroup as ToggleGroupPrimitive } from "radix-ui";

interface SegmentedControlOption<T extends string> {
  value: T;
  label: string;
}

interface SegmentedControlProps<T extends string> {
  value: T;
  onValueChange: (value: T) => void;
  options: readonly SegmentedControlOption<T>[];
  /** The accessible name of the group. */
  "aria-label": string;
  className?: string;
}

/**
 * Moves the thumb to the checked option by setting `--seg-x` and `--seg-w` (px). It slides only when the user picks
 * another option; the first placement and a change of layout (resize, density) put it in place at once.
 */
function useSlidingThumb(ref: React.RefObject<HTMLDivElement | null>) {
  React.useLayoutEffect(() => {
    const group = ref.current;
    if (!group) return;
    const thumb = group.querySelector<HTMLElement>('[data-slot="segmented-thumb"]');
    const place = (slide: boolean) => {
      const checked = group.querySelector<HTMLElement>('[role="radio"][data-state="on"]');
      if (!checked) return;
      if (thumb) thumb.style.transition = slide ? "" : "none";
      group.style.setProperty("--seg-x", `${checked.offsetLeft}px`);
      group.style.setProperty("--seg-w", `${checked.offsetWidth}px`);
    };
    place(false);
    const changes = new MutationObserver(() => place(true));
    changes.observe(group, { attributes: true, attributeFilter: ["data-state"], subtree: true });
    const sizes = typeof ResizeObserver === "undefined" ? undefined : new ResizeObserver(() => place(false));
    sizes?.observe(group);
    return () => {
      changes.disconnect();
      sizes?.disconnect();
    };
  }, [ref]);
}

/**
 * A single choice among two to five options (components.md, "Segmented control"). Exactly one option is checked:
 * Radix reports `""` when the checked option is pressed again, and that is ignored here.
 */
function SegmentedControl<T extends string>({
  value,
  onValueChange,
  options,
  className,
  "aria-label": ariaLabel,
}: SegmentedControlProps<T>) {
  const ref = React.useRef<HTMLDivElement>(null);
  useSlidingThumb(ref);
  return (
    <ToggleGroupPrimitive.Root
      ref={ref}
      type="single"
      data-slot="segmented-control"
      aria-label={ariaLabel}
      value={value}
      onValueChange={(next) => {
        if (next) onValueChange(next as T);
      }}
      className={cn(
        "relative inline-flex h-(--control-height) w-fit items-center rounded-md bg-muted p-0.5 text-[length:var(--font-size-base)]",
        className,
      )}
    >
      <span
        aria-hidden
        data-slot="segmented-thumb"
        className="pointer-events-none absolute top-0.5 bottom-0.5 left-0 rounded-sm border border-input bg-card transition-[transform,width] duration-[250ms] ease-(--ease) motion-reduce:transition-none [transform:translateX(var(--seg-x,0px))] [width:var(--seg-w,0px)]"
      />
      {options.map((option) => (
        <ToggleGroupPrimitive.Item
          key={option.value}
          value={option.value}
          data-slot="segmented-item"
          className="relative z-10 inline-flex h-full items-center justify-center rounded-sm px-3 font-normal whitespace-nowrap text-muted-foreground outline-none hover:text-foreground focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-2 focus-visible:ring-offset-background data-[state=on]:font-medium data-[state=on]:text-foreground"
        >
          {option.label}
        </ToggleGroupPrimitive.Item>
      ))}
    </ToggleGroupPrimitive.Root>
  );
}

export { SegmentedControl };
export type { SegmentedControlOption, SegmentedControlProps };
