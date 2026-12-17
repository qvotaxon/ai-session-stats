import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { RouterProvider } from "@tanstack/react-router";
import { render } from "@testing-library/react";
import type { ReactElement } from "react";
import { UpdateRestartProvider } from "@/common/updateRestart/UpdateRestartProvider";
import { ThemeProvider } from "@/common/theme/ThemeProvider";
import { TooltipProvider } from "@/components/ui/tooltip";
import { createTestRouter } from "@/routes/routes";

export const createTestQueryClient = () =>
  new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 }, mutations: { retry: false } } });

export const renderWithQuery = (ui: ReactElement) =>
  render(
    <QueryClientProvider client={createTestQueryClient()}>
      <UpdateRestartProvider>{ui}</UpdateRestartProvider>
    </QueryClientProvider>,
  );

export const renderApp = (initialPath: string) => {
  const router = createTestRouter(initialPath);
  const view = render(
    <ThemeProvider>
      <QueryClientProvider client={createTestQueryClient()}>
        <TooltipProvider>
          <UpdateRestartProvider>
            <RouterProvider router={router} />
          </UpdateRestartProvider>
        </TooltipProvider>
      </QueryClientProvider>
    </ThemeProvider>,
  );
  return { router, ...view };
};
