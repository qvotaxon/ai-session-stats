import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { RouterProvider } from "@tanstack/react-router";
import { render } from "@testing-library/react";
import type { ReactElement } from "react";
import { vi } from "vitest";
import { appUpdateApi } from "@/features/app-update/api";
import { usageHistoryApi } from "@/features/usage-history/api";
import { makeConsentView, makeUsageHistory } from "@/features/usage-history/testData";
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

export const renderApp = (initialPath: string, queryClient: QueryClient = createTestQueryClient()) => {
  // The shell asks /version once for the what's-new dialog. A preview version never opens it; a test that needs a real
  // version mocks appUpdateApi.version itself before rendering.
  if (!vi.isMockFunction(appUpdateApi.version)) vi.spyOn(appUpdateApi, "version").mockResolvedValue("0.0.0-test");
  // The consent view of the shell and Home. By default nothing asks and nothing is paused; a test that needs another
  // view mocks usageHistoryApi.consent itself before rendering.
  if (!vi.isMockFunction(usageHistoryApi.consent)) {
    vi.spyOn(usageHistoryApi, "consent").mockResolvedValue(makeConsentView());
  }
  // The usage history card of Settings reads this; a test that needs other figures mocks usageHistoryApi.get itself
  // before rendering.
  if (!vi.isMockFunction(usageHistoryApi.get)) {
    vi.spyOn(usageHistoryApi, "get").mockResolvedValue(makeUsageHistory());
  }
  const router = createTestRouter(initialPath);
  const view = render(
    <ThemeProvider>
      <QueryClientProvider client={queryClient}>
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
