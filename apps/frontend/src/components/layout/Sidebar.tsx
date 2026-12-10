import { Link } from "@tanstack/react-router";
import { Activity, PanelLeftClose, PanelLeftOpen } from "lucide-react";
import { useLayoutEffect, useRef, type ReactNode, type RefObject } from "react";
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip";
import { cn } from "@/lib/utils";
import { NAV_GROUPS, SYSTEM_ITEMS, type NavItem } from "./navItems";

const RING =
  "outline-none focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-2 focus-visible:ring-offset-sidebar";

/** Collapsed items are icons only; the label moves into a tooltip. */
const CollapsedTip = ({ collapsed, label, children }: { collapsed: boolean; label: string; children: ReactNode }) =>
  collapsed ? (
    <Tooltip>
      <TooltipTrigger asChild>{children}</TooltipTrigger>
      <TooltipContent side="right">{label}</TooltipContent>
    </Tooltip>
  ) : (
    children
  );

interface NavLinkProps {
  item: NavItem;
  active: boolean;
  collapsed: boolean;
  showHint: boolean;
}

const NavLink = ({ item, active, collapsed, showHint }: NavLinkProps) => {
  const Icon = item.icon;
  return (
    <CollapsedTip collapsed={collapsed} label={item.label}>
      <Link
        {...item.target}
        data-nav-id={item.id}
        aria-label={collapsed ? item.label : undefined}
        aria-current={active ? "page" : undefined}
        className={cn(
          "relative flex h-[30px] items-center gap-2 rounded-md px-2 text-[13px] transition-colors duration-[120ms] hover:bg-hover hover:text-foreground",
          RING,
          active
            ? "font-medium text-foreground before:absolute before:inset-y-1 before:left-0 before:w-0.5 before:rounded-full before:bg-brand"
            : "text-muted-foreground",
        )}
      >
        <Icon className={cn("size-4 shrink-0", active && "text-brand")} aria-hidden />
        {!collapsed && <span className="flex-1 truncate">{item.label}</span>}
        {!collapsed && showHint && item.goKey && (
          <kbd className="font-mono text-[11px] font-normal text-subtle-foreground" aria-hidden>
            G {item.goKey.toUpperCase()}
          </kbd>
        )}
      </Link>
    </CollapsedTip>
  );
};

/**
 * The `--hover` pill behind the active item. A route change slides it to the new item (220 ms, `--ease`; off under
 * reduced motion), also from the main group to the system group. Any other re-measure (a resize that moves the
 * pinned system block, the collapse button appearing, the main navigation scrolling) moves it without a slide.
 */
const usePill = (
  asideRef: RefObject<HTMLElement | null>,
  activeId: string | undefined,
  collapsed: boolean,
  narrow: boolean,
) => {
  const pillRef = useRef<HTMLDivElement>(null);
  const placedFor = useRef<string | undefined | null>(null);
  // The last applied target: a re-measure that finds the same target must not cancel a running slide.
  const applied = useRef<string | null>(null);

  useLayoutEffect(() => {
    const aside = asideRef.current;
    const pill = pillRef.current;
    if (!aside || !pill) return;

    const measure = (slide: boolean) => {
      const link = activeId ? aside.querySelector<HTMLElement>(`[data-nav-id="${activeId}"]`) : null;
      if (!link) {
        pill.style.opacity = "0";
        pill.dataset.activeId = "";
        applied.current = null;
        return;
      }
      const top = link.getBoundingClientRect().top - aside.getBoundingClientRect().top;
      const target = `${top}/${link.offsetHeight}`;
      if (!slide && target === applied.current) return;
      applied.current = target;
      if (!slide) pill.style.transition = "none";
      pill.style.height = `${link.offsetHeight}px`;
      pill.style.transform = `translateY(${top}px)`;
      pill.style.opacity = "1";
      pill.dataset.activeId = activeId ?? "";
      if (!slide) {
        void pill.offsetHeight;
        pill.style.transition = "";
      }
    };

    // The first placement must not slide in from the top.
    measure(placedFor.current !== null && placedFor.current !== activeId);
    placedFor.current = activeId;

    const remeasure = () => measure(false);
    const mainNav = aside.querySelector<HTMLElement>('nav[aria-label="Main navigation"]');
    const observer = typeof ResizeObserver === "function" ? new ResizeObserver(remeasure) : undefined;
    observer?.observe(aside);
    mainNav?.addEventListener("scroll", remeasure, { passive: true });
    return () => {
      observer?.disconnect();
      mainNav?.removeEventListener("scroll", remeasure);
    };
  }, [asideRef, activeId, collapsed, narrow]);

  return pillRef;
};

interface SidebarProps {
  activeId: string | undefined;
  collapsed: boolean;
  onToggleCollapsed: () => void;
  /** Shortcut hints are shown only while global single-key shortcuts are on. */
  showShortcutHints: boolean;
  /** Below 900 px the sidebar is forced to icons, so the collapse control is not offered. */
  narrow: boolean;
}

export const Sidebar = ({ activeId, collapsed, onToggleCollapsed, showShortcutHints, narrow }: SidebarProps) => {
  const asideRef = useRef<HTMLElement>(null);
  const pillRef = usePill(asideRef, activeId, collapsed, narrow);
  const CollapseIcon = collapsed ? PanelLeftOpen : PanelLeftClose;
  const collapseLabel = collapsed ? "Expand sidebar" : "Collapse sidebar";
  return (
    <aside
      ref={asideRef}
      className={cn(
        "relative flex shrink-0 flex-col border-r bg-sidebar transition-[width] duration-[250ms] ease-(--ease)",
        collapsed ? "w-14" : "w-56",
      )}
    >
      <div
        ref={pillRef}
        data-testid="nav-pill"
        aria-hidden
        className="pointer-events-none absolute inset-x-2 top-0 rounded-md bg-hover opacity-0 transition-[transform,height,opacity] duration-[220ms] ease-(--ease) motion-reduce:transition-none"
      />
      <div className="flex h-12 shrink-0 items-center px-2">
        <Link
          to="/"
          aria-label="Session Insights, home"
          className={cn("flex h-[30px] items-center gap-2 rounded-md px-2 font-semibold", RING)}
        >
          <Activity className="size-4 shrink-0 text-brand" aria-hidden />
          {!collapsed && <span className="truncate">Session Insights</span>}
        </Link>
      </div>
      <nav aria-label="Main navigation" className="flex-1 space-y-3 overflow-y-auto px-2 py-2">
        {NAV_GROUPS.map((group) => (
          <div key={group.label} role="group" aria-label={group.label}>
            {collapsed ? (
              <div className="mx-2 mb-1 border-t" aria-hidden />
            ) : (
              <div className="px-2 pb-1 text-[11px] font-medium text-subtle-foreground" aria-hidden>
                {group.label}
              </div>
            )}
            <div className="space-y-0.5">
              {group.items.map((item) => (
                <NavLink
                  key={item.id}
                  item={item}
                  active={item.id === activeId}
                  collapsed={collapsed}
                  showHint={showShortcutHints}
                />
              ))}
            </div>
          </div>
        ))}
      </nav>
      <div className="space-y-0.5 border-t px-2 py-2">
        <nav aria-label="System" className="space-y-0.5">
          {SYSTEM_ITEMS.map((item) => (
            <NavLink
              key={item.id}
              item={item}
              active={item.id === activeId}
              collapsed={collapsed}
              showHint={showShortcutHints}
            />
          ))}
        </nav>
        {!narrow && (
          <CollapsedTip collapsed={collapsed} label={collapseLabel}>
            <button
              type="button"
              onClick={onToggleCollapsed}
              aria-label={collapseLabel}
              className={cn(
                "flex h-[30px] w-full items-center gap-2 rounded-md px-2 text-[13px] text-muted-foreground transition-colors duration-[120ms] hover:bg-hover hover:text-foreground",
                RING,
              )}
            >
              <CollapseIcon className="size-4 shrink-0" aria-hidden />
              {!collapsed && <span className="flex-1 truncate text-left">Collapse</span>}
              {!collapsed && showShortcutHints && (
                <kbd className="font-mono text-[11px] font-normal text-subtle-foreground" aria-hidden>
                  [
                </kbd>
              )}
            </button>
          </CollapsedTip>
        )}
      </div>
    </aside>
  );
};
