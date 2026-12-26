import { linkOptions, type LinkProps } from "@tanstack/react-router";
import { ChartLine, House, ListTree, Plug, Settings, Sparkles, type LucideIcon } from "lucide-react";
import { DEFAULT_SESSIONS_SEARCH } from "@/features/sessions/searchParams";
import { DEFAULT_TRENDS_SEARCH } from "@/features/trends/searchParams";

export interface NavItem {
  id: string;
  label: string;
  target: LinkProps;
  icon: LucideIcon;
  /** Second key of the `G` then <key> shortcut. Only pages that exist get one. */
  goKey?: string;
}

export interface NavGroup {
  /** Shown as a small label above the items. */
  label: string;
  items: NavItem[];
}

const home: NavItem = { id: "home", label: "Home", target: linkOptions({ to: "/" }), icon: House, goKey: "h" };
const sessions: NavItem = {
  id: "sessions",
  label: "Sessions",
  target: linkOptions({ to: "/sessions", search: DEFAULT_SESSIONS_SEARCH }),
  icon: ListTree,
  goKey: "s",
};
const trends: NavItem = {
  id: "trends",
  label: "Trends",
  target: linkOptions({ to: "/trends", search: DEFAULT_TRENDS_SEARCH }),
  icon: ChartLine,
  goKey: "t",
};
const evolve: NavItem = {
  id: "evolve",
  label: "Evolve",
  target: linkOptions({ to: "/evolve", search: {} }),
  icon: Sparkles,
};
const harness: NavItem = { id: "harness", label: "Harness", target: linkOptions({ to: "/harness" }), icon: Plug };
const settings: NavItem = {
  id: "settings",
  label: "Settings",
  target: linkOptions({ to: "/settings" }),
  icon: Settings,
  goKey: ",",
};

/** Groups follow docs/design-system/patterns.md. Repositories has no page yet, so it has no group (no dead links). */
export const NAV_GROUPS: NavGroup[] = [
  { label: "You", items: [home, sessions, trends, evolve] },
  { label: "Harness", items: [harness] },
];

/** The system group, at the bottom of the sidebar. */
export const SYSTEM_ITEMS: NavItem[] = [settings];

export const ALL_NAV_ITEMS: NavItem[] = [...NAV_GROUPS.flatMap((group) => group.items), ...SYSTEM_ITEMS];

/** Child pages of Settings: reachable from the Settings page, highlighted under Settings, with a breadcrumb. */
export interface ChildPage {
  id: string;
  label: string;
  target: LinkProps;
  parent: NavItem;
}

export const CHILD_PAGES: ChildPage[] = [
  { id: "changelog", label: "Changelog", target: linkOptions({ to: "/changelog" }), parent: settings },
  {
    id: "application-log",
    label: "Application log",
    target: linkOptions({ to: "/application-log" }),
    parent: settings,
  },
];

export interface BreadcrumbPart {
  label: string;
  /** Present for every part but the last. */
  target?: LinkProps;
}

export interface ResolvedLocation {
  /** The sidebar item that is highlighted for this location. */
  active: NavItem | undefined;
  breadcrumb: BreadcrumbPart[];
}

const trimTrailingSlash = (pathname: string) => (pathname.length > 1 ? pathname.replace(/\/+$/, "") : pathname);

/** Maps a pathname to its highlighted sidebar item and breadcrumb, so no route is without a place in the shell. */
export const resolveLocation = (rawPathname: string): ResolvedLocation => {
  const pathname = trimTrailingSlash(rawPathname);

  const child = CHILD_PAGES.find((page) => page.target.to === pathname);
  if (child) {
    return {
      active: child.parent,
      breadcrumb: [{ label: child.parent.label, target: child.parent.target }, { label: child.label }],
    };
  }

  if (pathname.startsWith("/sessions/")) {
    return { active: sessions, breadcrumb: [{ label: sessions.label, target: sessions.target }, { label: "Session" }] };
  }

  const item = ALL_NAV_ITEMS.find((candidate) => candidate.target.to === pathname);
  return { active: item, breadcrumb: item ? [{ label: item.label }] : [] };
};
