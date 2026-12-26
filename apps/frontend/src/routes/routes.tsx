import {
  createMemoryHistory,
  createRootRoute,
  createRoute,
  createRouter,
  lazyRouteComponent,
  type RouterHistory,
} from "@tanstack/react-router";
import { AppLayout } from "@/components/layout/AppLayout";
import { NotFound } from "@/components/layout/NotFound";
import { sessionsSearchSchema } from "@/features/sessions/searchParams";
import { trendsSearchSchema } from "@/features/trends/searchParams";
import { z } from "zod";

const rootRoute = createRootRoute({
  component: AppLayout,
  notFoundComponent: () => <NotFound />,
});

const indexRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/",
  component: lazyRouteComponent(() => import("../pages/DashboardPage")),
});

const sessionsRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/sessions",
  validateSearch: sessionsSearchSchema,
  component: lazyRouteComponent(() => import("../pages/SessionsPage")),
});

const trendsRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/trends",
  validateSearch: trendsSearchSchema,
  component: lazyRouteComponent(() => import("../pages/TrendsPage")),
});

const harnessRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/harness",
  component: lazyRouteComponent(() => import("../pages/HarnessPage")),
});

const evolveRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/evolve",
  validateSearch: z.object({ sessionId: z.guid().optional().catch(undefined) }),
  component: lazyRouteComponent(() => import("../pages/EvolvePage")),
});

// A child of the list route: the list stays mounted (focus, scroll, filters) and this renders in its side panel.
const sessionDetailRoute = createRoute({
  getParentRoute: () => sessionsRoute,
  path: "$sessionId",
  component: lazyRouteComponent(() => import("../pages/SessionDetailPage")),
});

const settingsRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/settings",
  component: lazyRouteComponent(() => import("../pages/SettingsPage")),
});

const applicationLogRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/application-log",
  component: lazyRouteComponent(() => import("../pages/ApplicationLogPage")),
});

const changelogRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/changelog",
  component: lazyRouteComponent(() => import("../pages/ChangelogPage")),
});

const routeTree = rootRoute.addChildren([
  indexRoute,
  sessionsRoute.addChildren([sessionDetailRoute]),
  trendsRoute,
  harnessRoute,
  evolveRoute,
  settingsRoute,
  applicationLogRoute,
  changelogRoute,
]);

export const createAppRouter = (history?: RouterHistory) => createRouter({ routeTree, history });

declare module "@tanstack/react-router" {
  interface Register {
    router: ReturnType<typeof createAppRouter>;
  }
}

export const router = createAppRouter();

/** Router bound to an in-memory history, for tests. */
export const createTestRouter = (initialPath: string) =>
  createAppRouter(createMemoryHistory({ initialEntries: [initialPath] }));
