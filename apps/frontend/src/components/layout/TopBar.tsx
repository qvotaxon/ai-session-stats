import { Link } from "@tanstack/react-router";
import { ChevronRight, Keyboard, Search } from "lucide-react";
import { Fragment, type ReactNode } from "react";
import { ThemeToggle } from "@/common/theme/ThemeToggle";
import { Button } from "@/components/ui/button";
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip";
import { DensityToggle } from "./DensityToggle";
import { NavigationProgress } from "./NavigationProgress";
import type { BreadcrumbPart } from "./navItems";

interface TopBarProps {
  breadcrumb: BreadcrumbPart[];
  onOpenPalette: () => void;
  onOpenHelp: () => void;
  /** Slot for the system status chip (#371). Empty while every status is fine. */
  statusChip?: ReactNode;
}

export const TopBar = ({ breadcrumb, onOpenPalette, onOpenHelp, statusChip }: TopBarProps) => (
  <header className="relative flex h-12 shrink-0 items-center gap-3 border-b bg-background px-5">
    <nav aria-label="Breadcrumb" className="min-w-0">
      <ol className="flex items-center gap-1 text-[13px] text-muted-foreground">
        {breadcrumb.map((part, index) => {
          const last = index === breadcrumb.length - 1;
          return (
            <Fragment key={part.label}>
              {/* The item must not clip (no truncate here): the focus ring sits outside the link. The text truncates. */}
              <li className="flex min-w-0 items-center gap-1">
                {index > 0 && <ChevronRight className="size-3.5 shrink-0 text-subtle-foreground" aria-hidden />}
                {last || !part.target ? (
                  <span aria-current={last ? "page" : undefined} className="truncate font-semibold text-foreground">
                    {part.label}
                  </span>
                ) : (
                  <Link {...part.target} className="truncate rounded-sm hover:text-foreground">
                    {part.label}
                  </Link>
                )}
              </li>
            </Fragment>
          );
        })}
      </ol>
    </nav>
    <div className="ml-auto flex items-center gap-2">
      {statusChip}
      <Button
        variant="outline"
        onClick={onOpenPalette}
        aria-label="Search and commands"
        aria-keyshortcuts="Control+K"
        className="w-48 justify-start font-normal text-muted-foreground"
      >
        <Search className="size-4" aria-hidden />
        <span className="flex-1 text-left">Search…</span>
        <kbd className="font-mono text-[11px] text-subtle-foreground" aria-hidden>
          Ctrl K
        </kbd>
      </Button>
      <ThemeToggle />
      <DensityToggle />
      <Tooltip>
        <TooltipTrigger asChild>
          <Button variant="outline" size="icon" onClick={onOpenHelp} aria-label="Keyboard shortcuts">
            <Keyboard className="size-4" aria-hidden />
          </Button>
        </TooltipTrigger>
        <TooltipContent side="bottom">Keyboard shortcuts</TooltipContent>
      </Tooltip>
    </div>
    <NavigationProgress />
  </header>
);
