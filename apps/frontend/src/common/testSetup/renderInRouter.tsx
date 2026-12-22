import { QueryClientProvider, type QueryClient } from "@tanstack/react-query";
import {
  createMemoryHistory,
  createRootRoute,
  createRoute,
  createRouter,
  RouterProvider,
  type AnyRouter,
  type RouteComponent,
} from "@tanstack/react-router";
import { render } from "@testing-library/react";
import { UpdateRestartProvider } from "@/common/updateRestart/UpdateRestartProvider";
import { TooltipProvider } from "@/components/ui/tooltip";
import { createTestQueryClient } from "./renderHelpers";

/** Renders a view that has no route yet, in a small in-memory router that knows `/settings`, the target of its links. */
export const renderInRouter = (View: RouteComponent, queryClient: QueryClient = createTestQueryClient()) => {
  const root = createRootRoute();
  const router: AnyRouter = createRouter({
    routeTree: root.addChildren([
      createRoute({ getParentRoute: () => root, path: "/", component: View }),
      createRoute({ getParentRoute: () => root, path: "/settings", component: () => <p>Settings</p> }),
    ]),
    history: createMemoryHistory({ initialEntries: ["/"] }),
  });
  const view = render(
    <QueryClientProvider client={queryClient}>
      <TooltipProvider>
        <UpdateRestartProvider>
          <RouterProvider router={router} />
        </UpdateRestartProvider>
      </TooltipProvider>
    </QueryClientProvider>,
  );
  return { queryClient, ...view };
};
