import { RouterProvider } from "@tanstack/react-router";
import { Suspense } from "react";
import { ErrorBoundary } from "react-error-boundary";
import { Loader } from "@/common/Loader";
import { StartupGate } from "@/common/StartupGate";
import SomethingWentWrong from "@/common/SomethingWentWrong";
import { ThemeProvider } from "@/common/theme/ThemeProvider";
import { Toaster } from "@/components/ui/sonner";
import { UpdateRestartProvider } from "@/common/updateRestart/UpdateRestartProvider";
import { TooltipProvider } from "@/components/ui/tooltip";
import { router } from "@/routes/routes";

export const App = () => (
  <ThemeProvider>
    <ErrorBoundary FallbackComponent={SomethingWentWrong}>
      <TooltipProvider>
        <StartupGate>
          <UpdateRestartProvider>
            <Suspense fallback={<Loader />}>
              <RouterProvider router={router} />
            </Suspense>
          </UpdateRestartProvider>
        </StartupGate>
      </TooltipProvider>
      <Toaster position="bottom-right" richColors closeButton />
    </ErrorBoundary>
  </ThemeProvider>
);
